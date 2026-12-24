using System.Text.Json;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Cdns.Infrastructure.Services.Activity;

/// <summary>
/// Writes member_activity_logs rows. Uses its own DbContext scope so the row is never part of
/// the action's transaction, and swallows every failure so the caller's result is unchanged.
/// ActivityJson holds only the client IP, a truncated user agent and a reason code.
/// </summary>
public sealed class MemberActivityLogger(
    IServiceScopeFactory scopeFactory,
    IHttpContextAccessor httpContextAccessor,
    ILogger<MemberActivityLogger> logger,
    TimeProvider clock) : IMemberActivityLogger
{
    private const int MaxUserAgentLength = 256;
    private const int MaxOperationLength = 300;

    public async Task LogAsync(long memberId, MemberActivityEvent activityEvent, string operation, string? reason = null)
    {
        try
        {
            var row = CreateRow(httpContextAccessor, memberId, activityEvent, operation, reason, clock.GetUtcNow());

            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
            db.MemberActivityLogs.Add(row);
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            // The exception object is not passed to the logger: only its type is recorded.
            logger.LogWarning(
                "Member activity {Activity} for member {MemberId} not recorded ({ExceptionType})",
                activityEvent, memberId, ex.GetType().Name);
        }
    }

    /// <summary>One row in the shape every writer uses (also the lockout store).</summary>
    internal static MemberActivityLog CreateRow(
        IHttpContextAccessor http, long memberId, MemberActivityEvent activityEvent,
        string operation, string? reason, DateTimeOffset at) => new()
    {
        MemberId = memberId,
        Activity = activityEvent.ToString(),
        ActivityJson = JsonSerializer.Serialize(BuildDetails(http, reason)),
        StoredProcedureName = operation.Length > MaxOperationLength
            ? operation[..MaxOperationLength]
            : operation,
        LogDateTime = at,
    };

    private static Dictionary<string, string> BuildDetails(IHttpContextAccessor httpContextAccessor, string? reason)
    {
        var details = new Dictionary<string, string>();
        var context = httpContextAccessor.HttpContext;

        var ip = context?.Connection.RemoteIpAddress?.ToString();
        if (!string.IsNullOrEmpty(ip))
            details["ip"] = ip;

        var userAgent = context?.Request.Headers.UserAgent.ToString();
        if (!string.IsNullOrEmpty(userAgent))
        {
            details["userAgent"] = userAgent.Length > MaxUserAgentLength
                ? userAgent[..MaxUserAgentLength]
                : userAgent;
        }

        if (!string.IsNullOrEmpty(reason))
            details["reason"] = reason;

        return details;
    }
}
