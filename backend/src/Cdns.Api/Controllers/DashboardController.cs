using Cdns.Api.Authorization;
using Cdns.Application.Dashboard;
using Cdns.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Api.Controllers;

[ApiController]
[Authorize(Policy = "AdminOnly")]
[UserAuthorize]
[AccessAuthorize("CDNS.AdminPortal.Read")]
[Route("api/admin/dashboard")]
public sealed class DashboardController(CdnsDbContext db) : ControllerBase
{
    [HttpGet("subscription-status")]
    public async Task<ActionResult<SubscriptionStatusDto>> GetSubscriptionStatus(CancellationToken ct = default)
    {
        var todayStart = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero);
        var todayEnd = todayStart.AddDays(1);

        // Pending = SubscriptionRequest where Status == 0 AND member NOT in CompanyMemberMapping
        var mappedMemberIds = db.CompanyMemberMappings
            .Where(cm => !cm.IsDeleted)
            .Select(cm => cm.MemberId);

        var pending = await db.SubscriptionRequests
            .Where(sr => (sr.IsDeleted == null || !sr.IsDeleted.Value)
                      && sr.SubscriptionRequestStatusEnum == 0
                      && !mappedMemberIds.Contains(sr.MemberId))
            .CountAsync(ct);

        // Active = MemberSubscription where Status == 1 AND ExpiryDate >= today
        var active = await db.MemberSubscriptions
            .Where(ms => ms.MemberSubscriptionStatusEnum == 1
                      && ms.ExpiryDate != null
                      && ms.ExpiryDate.Value >= todayStart)
            .CountAsync(ct);

        // Expired = MemberSubscription where Status == 4 OR ExpiryDate <= today
        // Note: Preserves the old overlap quirk where a subscription expiring today
        // can fall into both Active and Expired counts.
        var expired = await db.MemberSubscriptions
            .Where(ms => ms.MemberSubscriptionStatusEnum == 4
                      || (ms.ExpiryDate != null && ms.ExpiryDate.Value <= todayEnd))
            .CountAsync(ct);

        var all = pending + active + expired;

        return Ok(new SubscriptionStatusDto
        {
            All = all,
            Pending = pending,
            Active = active,
            Expired = expired
        });
    }

    [HttpGet("member-details")]
    public async Task<ActionResult<MemberDetailsDto>> GetMemberDetails(CancellationToken ct = default)
    {
        // Count actual member records; Member's query filter excludes soft-deleted rows.
        var memberGroups = await db.Members
            .GroupBy(member => (int)member.MemberType)
            .Select(g => new { MemberType = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var otherMembers = memberGroups.FirstOrDefault(g => g.MemberType == 1)?.Count ?? 0;
        var companyMembers = memberGroups.FirstOrDefault(g => g.MemberType == 2)?.Count ?? 0;
        var total = await db.Members.CountAsync(ct);

        var byStatus = new Dictionary<string, int>
        {
            ["Company Members"] = companyMembers,
            ["Other Members"] = otherMembers,
            ["Total Members"] = total
        };

        return Ok(new MemberDetailsDto
        {
            TotalMembers = total,
            CompanyMembers = companyMembers,
            OtherMembers = otherMembers,
            ByStatus = byStatus
        });
    }

    [HttpGet("cusdec-acknowledgement")]
    public async Task<ActionResult<CusDecAcknowledgementDto>> GetCusDecAcknowledgement(CancellationToken ct = default)
    {
        // Acknowledged (Claimed) = either claimant ID is set
        var acknowledged = await db.CusDecs
            .Where(cd => cd.DeclarantClaimedById != null || cd.ConsigneeClaimedById != null)
            .CountAsync(ct);

        // Disclaimed = either disclaimer ID is set
        var disclaimed = await db.CusDecs
            .Where(cd => cd.DeclarantDisclaimedById != null || cd.ConsigneeDisclaimedById != null)
            .CountAsync(ct);

        // Pending = all four claim/disclaim IDs are null
        var pending = await db.CusDecs
            .Where(cd => cd.DeclarantClaimedById == null
                      && cd.ConsigneeClaimedById == null
                      && cd.DeclarantDisclaimedById == null
                      && cd.ConsigneeDisclaimedById == null)
            .CountAsync(ct);

        var total = await db.CusDecs.CountAsync(ct);

        return Ok(new CusDecAcknowledgementDto
        {
            TotalCusDecs = total,
            AcknowledgedCusDecs = acknowledged,
            DisclaimedCusDecs = disclaimed,
            PendingCusDecs = pending
        });
    }

    [HttpGet("sync-status")]
    public async Task<ActionResult<List<SyncStatusItemDto>>> GetSyncStatus(CancellationToken ct = default)
    {
        var apps = await db.TaskScheduleAppDetails
            .OrderBy(a => a.TaskScheduleAppDetailId)
            .ToListAsync(ct);

        var result = apps.Select(app => new SyncStatusItemDto
        {
            AppName = app.AppName,
            LastRunTime = app.LastRunDateTime,
            SuccessStatus = app.IsSuccess,
            ErrorText = app.Errors
        }).ToList();

        return Ok(result);
    }
}

