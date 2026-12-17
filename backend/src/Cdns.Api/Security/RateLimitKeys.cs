using System.Security.Claims;

namespace Cdns.Api.Security;

/// <summary>
/// Builds the rate-limit partition keys. Reads only <see cref="HttpContext.User"/> claims and the
/// remote IP, so switching Admin from a JWT to a cookie only needs the claim lookup below to change.
/// </summary>
public static class RateLimitKeys
{
    public const string UnknownIp = "unknown";

    /// <summary>Key for the general limit: the account when signed in, otherwise the IP.</summary>
    public static string GeneralKey(HttpContext context) =>
        PartitionKey(context.User, ClientIp(context));

    public static string ClientIp(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? UnknownIp;

    /// <summary>
    /// Member and Master sessions carry a <c>MemberType</c> claim and are keyed by
    /// <see cref="ClaimTypes.NameIdentifier"/>. Admin JWTs carry <c>sub</c>. The prefixes keep
    /// an Admin and a Member with the same number in separate buckets. A signed-in user with no
    /// usable ID claim falls back to the IP.
    /// </summary>
    public static string PartitionKey(ClaimsPrincipal? user, string remoteIp)
    {
        if (user?.Identity?.IsAuthenticated == true)
        {
            if (user.HasClaim(claim => claim.Type == "MemberType"))
            {
                var memberId = user.FindFirstValue(ClaimTypes.NameIdentifier);
                if (!string.IsNullOrWhiteSpace(memberId))
                    return "member:" + memberId;
            }
            else
            {
                var employeeId = user.FindFirstValue("sub");
                if (!string.IsNullOrWhiteSpace(employeeId))
                    return "admin:" + employeeId;
            }
        }

        return "ip:" + remoteIp;
    }
}
