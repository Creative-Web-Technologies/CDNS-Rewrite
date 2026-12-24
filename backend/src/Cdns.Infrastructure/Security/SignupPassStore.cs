using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;

namespace Cdns.Infrastructure.Security;

public enum SignupPassCheck
{
    Ok,
    Missing,
    Expired,
    WrongTin,
    UsedUp
}

/// <summary>
/// The signup pass returned by a successful verify-tin (the Turnstile-protected step).
/// It is random, bound to one TIN, valid for 15 minutes and good for at most 5 register
/// calls (resends included). Held in <see cref="IMemoryCache"/>; no entry means no pass.
/// </summary>
public sealed class SignupPassStore
{
    public const int MaxUses = 5;
    public const int MaxPassLength = 128;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    private const string Prefix = "signup-pass:";

    private readonly IMemoryCache _cache;
    private readonly TimeProvider _clock;
    private readonly object _gate = new();

    public SignupPassStore(IMemoryCache cache, TimeProvider clock)
    {
        _cache = cache;
        _clock = clock;
    }

    private sealed class Pass
    {
        public required string Tin { get; init; }
        public required DateTimeOffset ExpiresAt { get; init; }
        public int Uses { get; set; }
    }

    public string Issue(string tin)
    {
        var pass = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        lock (_gate)
        {
            _cache.Set(Prefix + pass,
                new Pass { Tin = tin, ExpiresAt = _clock.GetUtcNow() + Lifetime },
                new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = Lifetime });
        }
        return pass;
    }

    /// <summary>
    /// Spends one use of <paramref name="pass"/> for <paramref name="tin"/>. A call with the
    /// wrong TIN also spends a use, so a pass cannot be used to probe other TINs.
    /// </summary>
    public SignupPassCheck TryUse(string? pass, string tin)
    {
        if (string.IsNullOrEmpty(pass) || pass.Length > MaxPassLength)
            return SignupPassCheck.Missing;

        var key = Prefix + pass;
        lock (_gate)
        {
            if (!_cache.TryGetValue(key, out Pass? entry) || entry is null)
                return SignupPassCheck.Missing;

            if (_clock.GetUtcNow() >= entry.ExpiresAt)
            {
                _cache.Remove(key);
                return SignupPassCheck.Expired;
            }

            if (entry.Uses >= MaxUses)
                return SignupPassCheck.UsedUp;

            entry.Uses++;
            return string.Equals(entry.Tin, tin, StringComparison.Ordinal)
                ? SignupPassCheck.Ok
                : SignupPassCheck.WrongTin;
        }
    }
}
