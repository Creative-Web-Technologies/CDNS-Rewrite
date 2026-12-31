using System.Globalization;
using Cdns.Api.Authorization;
using Cdns.Application.Dtos.AdminDashboard;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Api.Controllers;

[ApiController]
[Authorize(Policy = "AdminOnly")]
[UserAuthorize]
[AccessAuthorize("CDNS.AdminPortal.Read")]
[Route("api/admin/dashboard/charts")]
public sealed class AdminDashboardChartsController(CdnsDbContext db) : ControllerBase
{
    private const int MaxDisclaimedTrendMonths = 60;

    /// <summary>Gets subscription counts using the legacy pending, active, and expired rules.</summary>
    [HttpGet("subscription-status")]
    public async Task<ActionResult<AdminDashboardSubscriptionStatusDto>> GetSubscriptionStatus(
        CancellationToken ct = default)
    {
        var todayUtc = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero);
        var mappedMemberIds = db.CompanyMemberMappings
            .AsNoTracking()
            .Select(mapping => mapping.MemberId);

        var pending = await db.SubscriptionRequests
            .AsNoTracking()
            .CountAsync(request => request.SubscriptionRequestStatusEnum == 0
                && !mappedMemberIds.Contains(request.MemberId), ct);
        var active = await db.MemberSubscriptions
            .AsNoTracking()
            .CountAsync(subscription =>
                subscription.MemberSubscriptionStatusEnum == (int)MemberSubscriptionStatusEnum.Activate
                && subscription.ExpiryDate >= todayUtc, ct);
        var expired = await db.MemberSubscriptions
            .AsNoTracking()
            .CountAsync(subscription =>
                subscription.MemberSubscriptionStatusEnum == (int)MemberSubscriptionStatusEnum.Expired
                || subscription.ExpiryDate <= todayUtc, ct);

        return Ok(new AdminDashboardSubscriptionStatusDto
        {
            Pending = pending,
            Active = active,
            Expired = expired
        });
    }

    /// <summary>Gets monthly declarant-disclaimed CusDec counts, padded across the requested UTC months.</summary>
    /// <param name="months">Number of UTC calendar months to include, up to 60.</param>
    [HttpGet("disclaimed-trend")]
    public async Task<ActionResult<List<AdminDashboardDisclaimedTrendDto>>> GetDisclaimedTrend(
        [FromQuery] int months = 12,
        CancellationToken ct = default)
    {
        if (months is < 1 or > MaxDisclaimedTrendMonths)
            return BadRequest(new { message = $"Months must be between 1 and {MaxDisclaimedTrendMonths}." });

        var now = DateTime.UtcNow;
        var currentMonth = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var firstMonth = currentMonth.AddMonths(1 - months);
        var endMonth = currentMonth.AddMonths(1);
        var dates = await db.CusDecs
            .AsNoTracking()
            .Where(item => item.DeclarantDisclaimedDateTime != null
                && item.DeclarantDisclaimedDateTime >= firstMonth
                && item.DeclarantDisclaimedDateTime < endMonth)
            .Select(item => item.DeclarantDisclaimedDateTime!.Value)
            .ToListAsync(ct);
        var countsByMonth = dates
            .GroupBy(date => (date.Year, date.Month))
            .ToDictionary(group => group.Key, group => group.Count());
        var result = Enumerable.Range(0, months)
            .Select(offset =>
            {
                var month = firstMonth.AddMonths(offset);
                return new AdminDashboardDisclaimedTrendDto
                {
                    Month = month.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                    Count = countsByMonth.GetValueOrDefault((month.Year, month.Month))
                };
            })
            .ToList();

        return Ok(result);
    }
}
