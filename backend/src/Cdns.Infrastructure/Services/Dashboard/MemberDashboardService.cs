using Cdns.Application.Feature.Dashboard;
using Cdns.Application.Feature.Subscriptions;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Cusdec;
using Cdns.Infrastructure.Services.Subscriptions;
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

        var requestStatuses = await SubscriptionRequestScope.ForMember(_db, memberId)
            .Select(r => r.SubscriptionRequestStatusEnum ?? -1)
            .ToListAsync(ct);

        // Usable subscriptions (access list: shared SQL rule + HMAC verification)
        // decide which declarations are visible and drive the nearest-expiry tile.
        var ownSubs = _db.MemberSubscriptions.Where(s => s.MemberId == memberId);
        var usableSubs = await _access.GetUsableAsync(ownSubs, today, ct);

        // Subscription tiles: the same usable and expired rules (company + HMAC key)
        // as the member's subscription list, so each tile matches its list.
        var expiredSubs = await _access.GetExpiredUsableAsync(ownSubs, today, ct);

        var scopes = usableSubs
            .Where(s => DashboardSupport.Key(s.Company.TinNumber) is not null)
            .Select(s => new DashboardSupport.Scope(
                DashboardSupport.Key(s.Company.TinNumber)!, (SubscriptionType)s.SubscriptionTypeEnum))
            .ToList();

        var nowColombo = SriLankaTime.ToColombo(now.UtcDateTime);
        var weekly = await MemberCompletionQuery.WeeklyAsync(
            _db, memberId, DateOnly.FromDateTime(nowColombo), ct);

        var nearest = usableSubs
            .OrderBy(s => s.ExpiryDate)
            .Select(s => ToNearestExpiry(s.Company.CompanyName, s.SubscriptionTypeEnum, s.StartDate, s.ExpiryDate!.Value, now))
            .FirstOrDefault();

        // The one exited and cancelled rule, for the counts, the status card and clearance time.
        var rules = await CusDecFinishingRules.LoadAsync(_db, ct);
        var declarationStatus = await LoadDeclarationStatusAsync(rules, memberId, usableSubs, ct);

        return new MemberDashboardSummary(
            Subscriptions: DashboardCalculator.SubscriptionCounts(
                requestStatuses, usableSubs.Count, expiredSubs.Count),
            CusDecs: await DashboardSupport.CountVisibleCusDecsAsync(_db, rules, scopes, ct),
            DeclarationStatus: declarationStatus,
            MonthlyCompleted: await MemberCompletionQuery.MonthlyAsync(_db, memberId, nowColombo.Year, ct),
            Weekly: weekly,
            WeeklyAverage: DashboardCalculator.WeeklyAverage(weekly),
            Clearances: await MemberClearanceQuery.LoadAsync(_db, rules, memberId, ct),
            NearestExpiry: nearest,
            RecentNotifications: await DashboardSupport.LoadRecentNotificationsAsync(_db, memberId, ct));
    }

    public Task<int> GetUnreadNotificationCountAsync(CancellationToken ct = default) =>
        DashboardSupport.UnreadNotificationCountAsync(_db, _currentUser.MemberId, ct);

    /// <summary>
    /// Counts in-progress / completed / cancelled declarations for the member
    /// status card. Delegates query construction to DeclarationStatusQuery.Build,
    /// then aggregates the min-rank-per-CusDec into three buckets.
    /// </summary>
    private async Task<DeclarationStatusCounts> LoadDeclarationStatusAsync(
        CusDecFinishingRules rules,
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

        return await DeclarationStatusQuery.Build(_db, rules, memberId, declCompanyIds, consCompanyIds)
            .FirstOrDefaultAsync(ct)
            ?? new DeclarationStatusCounts(0, 0, 0);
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
