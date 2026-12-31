using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Services.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Cdns.Infrastructure.Services.Activity;

/// <summary>
/// One application log line for a failed login on an unknown or inactive account. These have no
/// attempt limit, so they are not saved to member_activity_logs, where they could fill the table.
/// The typed user name is never written, because people sometimes type a password there. A short
/// keyed tag shows whether the same name was tried again; the key is random, lives only in this
/// process and is never saved, so a tag cannot be matched against guesses offline.
/// </summary>
public sealed class RefusedLoginLog(
    IHttpContextAccessor httpContextAccessor,
    ILogger<RefusedLoginLog> logger,
    TimeProvider clock)
{
    /// <summary>
    /// Failed logins written per minute by this process. The rest are counted: one line says the
    /// limit was reached, and the next failure after that minute says how many were skipped.
    /// </summary>
    public const int MaxLinesPerMinute = 60;

    public const string UnknownUser = "UnknownUser";

    private const int MaxNameLength = 256;
    private const int TagLength = 8;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);
    private readonly Lock _gate = new();
    private DateTimeOffset _windowStart;
    private int _failures;

    /// <summary>Never throws: a logging problem must not change the login's answer.</summary>
    /// <param name="userName">As typed. Only its tag is written.</param>
    /// <param name="memberId">The member, or null when no account has this user name.</param>
    /// <param name="status">The account's status, or null when no account has this user name.</param>
    public void Record(string userName, long? memberId, UserStatusType? status)
    {
        try
        {
            var (number, skipped) = Count();

            if (skipped > 0)
                logger.LogWarning("Refused logins: {Skipped} more were not listed in the last busy minute", skipped);

            if (number <= MaxLinesPerMinute)
            {
                logger.LogWarning("Login refused: {Reason}, member {MemberId}, IP {ClientIp}, name tag {NameTag}",
                    status?.ToString() ?? UnknownUser,
                    memberId?.ToString(CultureInfo.InvariantCulture) ?? "none",
                    httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    NameTag(userName));
            }
            else if (number == MaxLinesPerMinute + 1)
            {
                logger.LogWarning("Refused logins: limit of {Limit} lines a minute reached, the rest are only counted",
                    MaxLinesPerMinute);
            }
        }
        catch (Exception)
        {
            // Nothing to report it to: the log itself is what failed.
        }
    }

    /// <summary>
    /// This failure's number in the current minute, and how many the previous one skipped (only
    /// for the first failure of a new minute). A clock set back also starts a new minute.
    /// </summary>
    private (int Number, int Skipped) Count()
    {
        var now = clock.GetUtcNow();
        lock (_gate)
        {
            var skipped = 0;
            if (now - _windowStart >= Window || now < _windowStart)
            {
                skipped = Math.Max(0, _failures - MaxLinesPerMinute);
                _windowStart = now;
                _failures = 0;
            }

            // Stops counting at the top instead of wrapping round to a number that is written again.
            if (_failures < int.MaxValue) _failures++;
            return (_failures, skipped);
        }
    }

    /// <summary>The same for a name typed with other casing or surrounding spaces, like the login itself.</summary>
    private string NameTag(string userName)
    {
        var name = userName.AsSpan().Trim();
        if (name.Length > MaxNameLength) name = name[..MaxNameLength];

        var hash = HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(AuthCacheKeys.NormalizeEmail(name.ToString())));
        return Convert.ToHexStringLower(hash)[..TagLength];
    }
}
