using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;

namespace Cdns.Infrastructure.Security;

/// <summary>
/// Short-lived, single-use tickets held in <see cref="IMemoryCache"/>: the master activation
/// ticket, the "signup OTP verified" grant and the sign-in code step. A ticket maps to a subject (member id, email).
/// <see cref="TryClaim"/> lets exactly one request proceed; it must end with
/// <see cref="Complete"/> (ticket gone) or <see cref="Release"/> (ticket usable again).
/// No entry, or an expired one, means the ticket is invalid.
/// </summary>
public sealed class AuthTicketStore
{
    public const string MasterActivation = "master-activation";
    public const string SignupVerified = "signup-verified";
    public const string LoginOtp = "login-otp";
    public const int MaxTicketLength = 128;

    private const string Prefix = "auth-ticket:";

    private readonly IMemoryCache _cache;
    private readonly TimeProvider _clock;
    private readonly object _gate = new();

    public AuthTicketStore(IMemoryCache cache, TimeProvider clock)
    {
        _cache = cache;
        _clock = clock;
    }

    private sealed class Ticket
    {
        public required string Subject { get; init; }
        public required DateTimeOffset ExpiresAt { get; init; }
        public bool Claimed { get; set; }
    }

    /// <summary>Creates a ticket with a new random 256-bit value and returns that value.</summary>
    public string Issue(string purpose, string subject, TimeSpan lifetime)
    {
        var ticket = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        Grant(purpose, ticket, subject, lifetime);
        return ticket;
    }

    /// <summary>Creates (or replaces) a ticket under a value the caller already holds.</summary>
    public void Grant(string purpose, string ticket, string subject, TimeSpan lifetime)
    {
        lock (_gate)
        {
            _cache.Set(Key(purpose, ticket),
                new Ticket { Subject = subject, ExpiresAt = _clock.GetUtcNow() + lifetime },
                new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = lifetime });
        }
    }

    /// <summary>True when the ticket is live and not claimed; does not change it.</summary>
    public bool TryPeek(string purpose, string? ticket, out string subject)
    {
        subject = string.Empty;
        if (!IsWellFormed(ticket)) return false;

        lock (_gate)
        {
            var entry = GetLive(Key(purpose, ticket!));
            if (entry is null || entry.Claimed) return false;
            subject = entry.Subject;
            return true;
        }
    }

    /// <summary>Claims a live, unclaimed ticket. Only one caller can hold the claim.</summary>
    public bool TryClaim(string purpose, string? ticket, out string subject)
    {
        subject = string.Empty;
        if (!IsWellFormed(ticket)) return false;

        lock (_gate)
        {
            var entry = GetLive(Key(purpose, ticket!));
            if (entry is null || entry.Claimed) return false;
            entry.Claimed = true;
            subject = entry.Subject;
            return true;
        }
    }

    /// <summary>Gives a claimed ticket back so the user can retry.</summary>
    public void Release(string purpose, string? ticket)
    {
        if (!IsWellFormed(ticket)) return;
        lock (_gate)
        {
            if (_cache.TryGetValue(Key(purpose, ticket!), out Ticket? entry) && entry is not null)
                entry.Claimed = false;
        }
    }

    /// <summary>Removes the ticket for good.</summary>
    public void Complete(string purpose, string? ticket)
    {
        if (!IsWellFormed(ticket)) return;
        lock (_gate)
        {
            _cache.Remove(Key(purpose, ticket!));
        }
    }

    private Ticket? GetLive(string key)
    {
        if (!_cache.TryGetValue(key, out Ticket? entry) || entry is null) return null;
        if (_clock.GetUtcNow() < entry.ExpiresAt) return entry;
        _cache.Remove(key);
        return null;
    }

    private static bool IsWellFormed(string? ticket) =>
        !string.IsNullOrEmpty(ticket) && ticket.Length <= MaxTicketLength;

    private static string Key(string purpose, string ticket) => $"{Prefix}{purpose}:{ticket}";
}
