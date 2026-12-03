using Cdns.Application.Feature.Dashboard;
using Cdns.Application.Feature.Subscriptions;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Services.Dashboard;

/// <summary>
/// Builds the member home dashboard. Every query is scoped to
/// <see cref="ICurrentUser.MemberId"/>.
/// </summary>
public sealed class MemberDashboardService : IMemberDashboardService
{
    private readonly CdnsDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IBusinessClock _clock;
    private readonly ISubscriptionAccessService _access;

    public MemberDashboardService(
        CdnsDbContext db,
        ICurrentUser currentUser,
        IBusinessClock clock,
        ISubscriptionAccessService access)
    {
        _db = db;
        _currentUser = currentUser;
        _clock = clock;
        _access = access;
    }

    public async Task<MemberDashboardSummary> GetSummaryAsync(CancellationToken ct = default)
    {
        var memberId = _currentUser.MemberId;
        var now = _clock.Now();
        var today = _clock.StartOfToday();

        // All of the member's subscriptions, reduced to the fields the display
        // counts need (status + expiry). Access scoping is handled separately below.
        var subs = await _db.MemberSubscriptions
            .Where(s => s.MemberId == memberId)
            .Select(s => new SubscriptionView(s.MemberSubscriptionStatusEnum, s.ExpiryDate))
            .ToListAsync(ct);

        var requestStatuses = await _db.SubscriptionRequests
            .Where(r => r.MemberId == memberId && r.IsDeleted != true)
            .Select(r => r.SubscriptionRequestStatusEnum ?? -1)
            .ToListAsync(ct);

        // Usable subscriptions (access list: shared SQL rule + HMAC verification)
        // decide which declarations are visible and drive the nearest-expiry tile.
        var usableSubs = await _access.GetUsableAsync(
            _db.MemberSubscriptions.Where(s => s.MemberId == memberId), today, ct);

        var scopes = usableSubs
            .Where(s => DashboardSupport.Key(s.Company.TinNumber) is not null)
            .Select(s => new DashboardSupport.Scope(
                DashboardSupport.Key(s.Company.TinNumber)!, (SubscriptionType)s.SubscriptionTypeEnum))
            .ToList();

        var visible = await DashboardSupport.LoadVisibleCusDecsAsync(_db, scopes, ct);
        var nowColombo = SriLankaTime.ToColombo(now.UtcDateTime);
        var weekly = DashboardCalculator.Weekly(visible, DateOnly.FromDateTime(nowColombo));

        var nearest = usableSubs
            .OrderBy(s => s.ExpiryDate)
            .Select(s => ToNearestExpiry(s.Company.CompanyName, s.SubscriptionTypeEnum, s.StartDate, s.ExpiryDate!.Value, now))
            .FirstOrDefault();

        var declarationStatus = await LoadDeclarationStatusAsync(memberId, usableSubs, ct);

        return new MemberDashboardSummary(
            Subscriptions: DashboardCalculator.SubscriptionCounts(
                requestStatuses, subs, today),
            CusDecs: DashboardCalculator.CountCusDecs(visible),
            DeclarationStatus: declarationStatus,
            MonthlyCompleted: DashboardCalculator.MonthlyCompleted(visible, nowColombo.Year),
            Weekly: weekly,
            WeeklyAverage: DashboardCalculator.WeeklyAverage(weekly),
            Clearances: DashboardCalculator.Clearances(visible),
            NearestExpiry: nearest,
            RecentNotifications: await DashboardSupport.LoadRecentNotificationsAsync(_db, memberId, ct));
    }

    public Task<int> GetUnreadNotificationCountAsync(CancellationToken ct = default) =>
        DashboardSupport.UnreadNotificationCountAsync(_db, _currentUser.MemberId, ct);

    /// <summary>
    /// Counts in-progress / completed / cancelled declarations for the member
    /// status card. Matching is by CompanyId (not TIN), scoped to declarations
    /// the member has claimed or completed on the matching side and not disclaimed.
    /// Rank order (MIN wins): 0=Cancelled, 1=InProgress, 2=Completed.
    /// Cancelled detection covers raw 'Cancelled' and any CDNS-mapped 'Cancelled'
    /// (case-insensitive) at the winning mapping level (office-specific beats default).
    /// A CusDec claimed by me and completed by another counts only if cancelled.
    /// Single SQL query: two side-queries UNION ALL'd, grouped by CusDecId with
    /// MIN(rank), then aggregated into three buckets.
    /// </summary>
    private async Task<DeclarationStatusCounts> LoadDeclarationStatusAsync(
        long memberId,
        IReadOnlyList<Domain.Entities.CompanySubscriptionManagement.MemberSubscription> usableSubs,
        CancellationToken ct)
    {
        var declCompanyIds = usableSubs
            .Where(s => s.SubscriptionTypeEnum == (int)SubscriptionType.Declarant)
            .Select(s => s.CompanyId)
            .Distinct()
            .ToList();

        var consCompanyIds = usableSubs
            .Where(s => s.SubscriptionTypeEnum == (int)SubscriptionType.Consignee)
            .Select(s => s.CompanyId)
            .Distinct()
            .ToList();

        if (declCompanyIds.Count == 0 && consCompanyIds.Count == 0)
            return new DeclarationStatusCounts(0, 0, 0);

        // Cancelled = rank 0 (wins), InProgress = rank 1, Completed = rank 2.
        // Cancelled detection: raw 'Cancelled' OR mapped CDNS 'Cancelled' (case-insensitive)
        // at the winning mapping level. Chosen: ANY mapping row at the winning level suffices.
        var cancelledIds = CusDecSpecifications.CancelledCusDecIds(_db);

        // Base filter: completed by me, OR claimed by me and not completed (InProgress),
        // OR claimed by me and cancelled (even if completed by another).
        var declRows = _db.CusDecs
            .Where(c =>
                c.DeclarantCompanyId.HasValue &&
                declCompanyIds.Contains(c.DeclarantCompanyId.Value) &&
                c.DeclarantDisclaimedById == null &&
                (
                    c.DeclarantCompletedById == memberId ||
                    (c.DeclarantClaimedById == memberId &&
                     (c.DeclarantCompletedById == null || cancelledIds.Contains(c.CusDecId)))
                ))
            .Select(c => new
            {
                c.CusDecId,
                Rank = cancelledIds.Contains(c.CusDecId) ? 0
                    : c.DeclarantCompletedById == memberId ? 2 : 1,
            });

        var consRows = _db.CusDecs
            .Where(c =>
                c.ConsigneeCompanyId.HasValue &&
                consCompanyIds.Contains(c.ConsigneeCompanyId.Value) &&
                c.ConsigneeDisclaimedById == null &&
                (
                    c.ConsigneeCompletedById == memberId ||
                    (c.ConsigneeClaimedById == memberId &&
                     (c.ConsigneeCompletedById == null || cancelledIds.Contains(c.CusDecId)))
                ))
            .Select(c => new
            {
                c.CusDecId,
                Rank = cancelledIds.Contains(c.CusDecId) ? 0
                    : c.ConsigneeCompletedById == memberId ? 2 : 1,
            });

        // Concat both sides, group by CusDecId keeping the most-terminal rank (MIN),
        // then count each bucket. All in one SQL query.
        IQueryable<int> minRankQuery;
        if (declCompanyIds.Count > 0 && consCompanyIds.Count > 0)
        {
            minRankQuery = declRows.Concat(consRows)
                .GroupBy(r => r.CusDecId)
                .Select(g => g.Min(r => r.Rank));
        }
        else if (declCompanyIds.Count > 0)
        {
            minRankQuery = declRows
                .GroupBy(r => r.CusDecId)
                .Select(g => g.Min(r => r.Rank));
        }
        else
        {
            minRankQuery = consRows
                .GroupBy(r => r.CusDecId)
                .Select(g => g.Min(r => r.Rank));
        }

        var result = await minRankQuery
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Cancelled  = g.Sum(r => r == 0 ? 1 : 0),
                InProgress = g.Sum(r => r == 1 ? 1 : 0),
                Completed  = g.Sum(r => r == 2 ? 1 : 0),
            })
            .FirstOrDefaultAsync(ct);

        return result is null
            ? new DeclarationStatusCounts(0, 0, 0)
            : new DeclarationStatusCounts(result.InProgress, result.Completed, result.Cancelled);
    }

    private static NearestExpiry ToNearestExpiry(
        string? companyName, int subscriptionTypeEnum,
        DateTimeOffset start, DateTimeOffset expiry, DateTimeOffset now)
    {
        var daysTotal = Math.Max(0, (int)Math.Round((expiry - start).TotalDays));
        var daysUsed = Math.Clamp((int)Math.Round((now - start).TotalDays), 0, daysTotal);
        var daysRemaining = Math.Max(0, (int)Math.Ceiling((expiry - now).TotalDays));
        return new NearestExpiry(
            companyName ?? "—",
            ((SubscriptionType)subscriptionTypeEnum).ToString(),
            start, expiry, daysTotal, daysUsed, daysRemaining);
    }
}
