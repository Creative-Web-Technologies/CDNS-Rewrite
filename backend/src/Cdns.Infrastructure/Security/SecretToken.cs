using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace Cdns.Infrastructure.Security;

/// <summary>
/// Session ids and signup tokens. The browser holds the value; the database and the memory cache
/// only ever get its hash, so reading them signs nobody in. A plain SHA-256 is enough because the
/// value is 256 random bits, which nobody can guess; without a salt the hash can use an index.
/// </summary>
public static class SecretToken
{
    public const string SessionCookie = "session_id";
    public const int MaxLength = 128;

    /// <summary>Length of a hash: 32 bytes in Base64Url.</summary>
    public const int HashLength = 43;

    public static string New() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>The value to store and look up. Null when the token is missing or oversized.</summary>
    public static string? Hash(string? token) =>
        string.IsNullOrEmpty(token) || token.Length > MaxLength
            ? null
            : Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>The hash of the caller's session id. Null without a usable cookie.</summary>
    public static string? HashFromCookie(HttpRequest? request) => Hash(request?.Cookies[SessionCookie]);
}
