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
/// Builds the company-master home dashboard, scoped to every company the
/// authenticated master is mapped to.
/// </summary>
public sealed class CompanyDashboardService : ICompanyDashboardService
{
    private readonly CdnsDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IBusinessClock _clock;
    private readonly ISubscriptionAccessService _access;

    public CompanyDashboardService(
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

    public async Task<CompanyDashboardSummary> GetSummaryAsync(CancellationToken ct = default)
    {
        var masterId = _currentUser.MemberId;
        var now = _clock.Now();
        var today = _clock.StartOfToday();

        // Companies this master administers.
        var companyIds = await _db.CompanyMemberMappings
            .Where(m => m.MemberId == masterId && !m.IsDeleted)
            .Join(_db.Companies, m => m.CompanyId, c => c.CompanyId, (m, c) => c.CompanyId)
            .Distinct()
            .ToListAsync(ct);

        // Pending excludes the master's own requests.
        var requestStatuses = await _db.SubscriptionRequests
            .Where(r => r.CompanyId != null && companyIds.Contains(r.CompanyId.Value)
                        && r.MemberId != masterId && r.IsDeleted != true)
            .Select(r => r.SubscriptionRequestStatusEnum ?? -1)
            .ToListAsync(ct);

        // Usable subscriptions (access list: shared SQL rule + HMAC verification)
        // decide which declarations are visible under these companies.
        var usableSubs = await _access.GetUsableAsync(
            _db.MemberSubscriptions.Where(s => companyIds.Contains(s.CompanyId)), today, ct);

        // Subscription tiles: company-wide Master scope (every mapped company's
        // subscriptions, whichever Master approved them), with the same usable and
        // expired rules and key check as the Master subscription list.
        var tileScope = MasterSubscriptionScope.For(_db, masterId);
        var tileActive = await _access.GetUsableAsync(tileScope, today, ct);
        var tileExpired = await _access.GetExpiredUsableAsync(tileScope, today, ct);

        var scopes = usableSubs
            .Where(s => DashboardSupport.Key(s.Company.TinNumber) is not null)
            .Select(s => new DashboardSupport.Scope(
                DashboardSupport.Key(s.Company.TinNumber)!, (SubscriptionType)s.SubscriptionTypeEnum))
            .ToList();

        // Company ids per side, from usable subscriptions only.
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

        // The one exited and cancelled rule, for the counts, the status card and clearance time.
        var rules = await CusDecFinishingRules.LoadAsync(_db, ct);
        var declarationStatus = declCompanyIds.Count == 0 && consCompanyIds.Count == 0
            ? new MasterDeclarationStatusCounts(0, 0, 0, 0)
            : await MasterDeclarationStatusQuery.Build(_db, rules, declCompanyIds, consCompanyIds)
                .FirstOrDefaultAsync(ct)
                ?? new MasterDeclarationStatusCounts(0, 0, 0, 0);

        var nowColombo = SriLankaTime.ToColombo(now.UtcDateTime);
        var weekly = await CompanyCompletionQuery.WeeklyAsync(
            _db, companyIds, DateOnly.FromDateTime(nowColombo), ct);

        return new CompanyDashboardSummary(
            Subscriptions: DashboardCalculator.SubscriptionCounts(
                requestStatuses, tileActive.Count, tileExpired.Count),
            CusDecs: await DashboardSupport.CountVisibleCusDecsAsync(_db, rules, scopes, ct),
            DeclarationStatus: declarationStatus,
            MonthlyCompleted: await CompanyCompletionQuery.MonthlyAsync(_db, companyIds, nowColombo.Year, ct),
            Weekly: weekly,
            WeeklyAverage: DashboardCalculator.WeeklyAverage(weekly),
            Clearances: await CompanyCompletionQuery.ClearancesAsync(_db, rules, companyIds, ct),
            RecentNotifications: await DashboardSupport.LoadRecentNotificationsAsync(_db, masterId, ct),
            PaymentSummary: await LoadPaymentSummaryAsync(masterId, ct));
    }

    public Task<int> GetUnreadNotificationCountAsync(CancellationToken ct = default) =>
        DashboardSupport.UnreadNotificationCountAsync(_db, _currentUser.MemberId, ct);

    /// <summary>
    /// All-time payment totals of the master's active companies. The table holds only TINs, so a row
    /// matches on the first nine characters of either one. Each row is counted once, even when both
    /// TINs match or two companies share the same nine characters.
    /// </summary>
    private async Task<PaymentSummary> LoadPaymentSummaryAsync(long masterId, CancellationToken ct)
    {
        var tins = await _db.CompanyMemberMappings
            .Where(m => m.MemberId == masterId && !m.IsDeleted)
            .Join(_db.Companies.Where(SubscriptionUsability.ActiveCompany),
                m => m.CompanyId, c => c.CompanyId, (m, c) => c.TinNumber)
            .ToListAsync(ct);
        var companyKeys = tins.Select(DashboardSupport.Key).OfType<string>().Distinct().ToList();

        if (companyKeys.Count == 0)
            return new PaymentSummary(0, 0, 0);

        var totals = await _db.CusDecPaymentSummaries
            .Where(p =>
                (p.DeclarantTinNumber != null && companyKeys.Contains(p.DeclarantTinNumber.Substring(0, 9))) ||
                (p.ConsigneeTinNumber != null && companyKeys.Contains(p.ConsigneeTinNumber.Substring(0, 9))))
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Cif = g.Sum(x => x.TotalCif ?? 0m),
                Tax = g.Sum(x => x.TotalTaxPaid ?? 0m),
                Inspection = g.Sum(x => x.InspectionRecoveries ?? 0m),
            })
            .FirstOrDefaultAsync(ct);

        return totals is null
            ? new PaymentSummary(0, 0, 0)
            : new PaymentSummary(totals.Cif, totals.Tax, totals.Inspection);
    }
}
