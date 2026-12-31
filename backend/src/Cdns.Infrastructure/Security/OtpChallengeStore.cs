using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;

namespace Cdns.Infrastructure.Security;

public enum OtpCheckResult
{
    Valid,
    Invalid
}

/// <summary>
/// Outcome of asking to send a code: allowed, or refused with the wait in seconds.
/// <see cref="RecordedAt"/> identifies the recorded send so <see cref="OtpChallengeStore.ReleaseSend"/> can undo it.
/// </summary>
public readonly record struct SendPermit(bool Allowed, int RetryAfterSeconds, DateTimeOffset RecordedAt = default);

/// <summary>
/// One-time codes held in <see cref="IMemoryCache"/>.
/// A code is valid for 10 minutes, dies after 5 wrong attempts, and is single use.
/// Sends are limited per key: one per 60 seconds and 5 per rolling hour.
/// Fails closed: no cache entry means the code is invalid. Every read-modify-write
/// runs under one lock, so parallel guesses cannot exceed the attempt limit.
/// Expiry is decided by <see cref="TimeProvider"/>; the cache's own expiry only cleans up.
/// </summary>
public sealed class OtpChallengeStore
{
    public const int MaxWrongAttempts = 5;
    public const int MaxSendsPerHour = 5;
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan SendWindow = TimeSpan.FromHours(1);

    private const string ChallengePrefix = "otp-challenge:";
    private const string SendLogPrefix = "otp-sends:";

    private readonly IMemoryCache _cache;
    private readonly TimeProvider _clock;
    private readonly object _gate = new();

    public OtpChallengeStore(IMemoryCache cache, TimeProvider clock)
    {
        _cache = cache;
        _clock = clock;
    }

    private sealed class Challenge
    {
        public required byte[] Salt { get; init; }
        public required byte[] Hash { get; init; }
        public required DateTimeOffset ExpiresAt { get; init; }
        public int WrongAttempts { get; set; }
    }

    private sealed class SendLog
    {
        public List<DateTimeOffset> Sends { get; } = new();
    }

    /// <summary>
    /// Records a send for <paramref name="sendKey"/> if the cooldown and hourly cap allow it.
    /// Call before generating or emailing a code; a refused permit records nothing.
    /// </summary>
    public SendPermit TryRecordSend(string sendKey)
    {
        var key = SendLogPrefix + sendKey;
        lock (_gate)
        {
            var now = _clock.GetUtcNow();
            var log = _cache.Get<SendLog>(key) ?? new SendLog();
            log.Sends.RemoveAll(t => t <= now - SendWindow);

            if (log.Sends.Count > 0)
            {
                var cooldownLeft = log.Sends[^1] + ResendCooldown - now;
                if (cooldownLeft > TimeSpan.Zero)
                    return new SendPermit(false, CeilSeconds(cooldownLeft));
            }

            if (log.Sends.Count >= MaxSendsPerHour)
                return new SendPermit(false, CeilSeconds(log.Sends[0] + SendWindow - now));

            log.Sends.Add(now);
            _cache.Set(key, log, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = SendWindow });
            return new SendPermit(true, 0, now);
        }
    }

    /// <summary>
    /// Undoes the send recorded by <paramref name="permit"/> (the email was never delivered):
    /// frees both the 60-second cooldown and its place in the hourly count, in one locked step.
    /// A refused permit, or one already released, changes nothing.
    /// </summary>
    public void ReleaseSend(string sendKey, SendPermit permit)
    {
        if (!permit.Allowed) return;

        var key = SendLogPrefix + sendKey;
        lock (_gate)
        {
            var log = _cache.Get<SendLog>(key);
            if (log is null) return;

            var index = log.Sends.IndexOf(permit.RecordedAt);
            if (index < 0) return;

            log.Sends.RemoveAt(index);
            if (log.Sends.Count == 0)
                _cache.Remove(key);
        }
    }

    /// <summary>Creates a new 6-digit code for <paramref name="challengeKey"/>, replacing any earlier one.</summary>
    public int Issue(string challengeKey)
    {
        var code = RandomNumberGenerator.GetInt32(100_000, 1_000_000); // [100000, 999999]
        var salt = RandomNumberGenerator.GetBytes(16);
        var challenge = new Challenge
        {
            Salt = salt,
            Hash = HashCode(salt, code.ToString()),
            ExpiresAt = _clock.GetUtcNow() + CodeLifetime
        };

        lock (_gate)
        {
            _cache.Set(ChallengePrefix + challengeKey, challenge,
                new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = CodeLifetime });
        }

        return code;
    }

    /// <summary>
    /// Checks <paramref name="otp"/>. A wrong or malformed code counts as an attempt; the fifth
    /// wrong attempt kills the code. With <paramref name="consume"/> a correct code is used up.
    /// </summary>
    public OtpCheckResult Check(string challengeKey, string? otp, bool consume)
    {
        var key = ChallengePrefix + challengeKey;
        lock (_gate)
        {
            if (!_cache.TryGetValue(key, out Challenge? challenge) || challenge is null)
                return OtpCheckResult.Invalid;

            if (challenge.WrongAttempts >= MaxWrongAttempts || _clock.GetUtcNow() >= challenge.ExpiresAt)
            {
                _cache.Remove(key);
                return OtpCheckResult.Invalid;
            }

            var candidate = HashCode(challenge.Salt, otp ?? string.Empty);
            if (!CryptographicOperations.FixedTimeEquals(candidate, challenge.Hash))
            {
                challenge.WrongAttempts++;
                if (challenge.WrongAttempts >= MaxWrongAttempts)
                    _cache.Remove(key);
                return OtpCheckResult.Invalid;
            }

            if (consume)
                _cache.Remove(key);

            return OtpCheckResult.Valid;
        }
    }

    /// <summary>True while a code for <paramref name="challengeKey"/> can still be used. Changes nothing.</summary>
    public bool HasLiveCode(string challengeKey)
    {
        lock (_gate)
        {
            return _cache.TryGetValue(ChallengePrefix + challengeKey, out Challenge? challenge)
                   && challenge is not null
                   && challenge.WrongAttempts < MaxWrongAttempts
                   && _clock.GetUtcNow() < challenge.ExpiresAt;
        }
    }

    /// <summary>Drops any live code for <paramref name="challengeKey"/>.</summary>
    public void Revoke(string challengeKey)
    {
        lock (_gate)
        {
            _cache.Remove(ChallengePrefix + challengeKey);
        }
    }

    private static byte[] HashCode(byte[] salt, string code)
    {
        var codeBytes = Encoding.UTF8.GetBytes(code);
        var buffer = new byte[salt.Length + codeBytes.Length];
        salt.CopyTo(buffer, 0);
        codeBytes.CopyTo(buffer, salt.Length);
        return SHA256.HashData(buffer);
    }

    private static int CeilSeconds(TimeSpan span) => Math.Max(1, (int)Math.Ceiling(span.TotalSeconds));
}
