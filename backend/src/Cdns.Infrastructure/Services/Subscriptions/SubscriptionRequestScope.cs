using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Infrastructure.Persistence;

namespace Cdns.Infrastructure.Services.Subscriptions;

/// <summary>
/// Which subscription requests a signed-in Member or Master sees. The request lists and the
/// Pending tiles on both dashboards use this, so a tile always matches its list.
/// </summary>
internal static class SubscriptionRequestScope
{
    /// <summary>The member's own requests, without those to a deleted company.</summary>
    public static IQueryable<SubscriptionRequest> ForMember(CdnsDbContext db, long memberId) =>
        db.SubscriptionRequests.Where(r =>
            r.MemberId == memberId
            && r.IsDeleted != true
            && !db.Companies.Any(c => c.CompanyId == r.CompanyId && c.IsDeleted));

    /// <summary>
    /// Requests to the Master's companies, without the Master's own and without those from a
    /// deleted member (the Member query filter leaves deleted members out).
    /// </summary>
    public static IQueryable<SubscriptionRequest> ForMaster(CdnsDbContext db, long masterId, List<int> companyIds) =>
        db.SubscriptionRequests.Where(r =>
            r.IsDeleted != true
            && r.CompanyId != null
            && companyIds.Contains(r.CompanyId.Value)
            && r.MemberId != masterId
            && db.Members.Any(m => m.MemberId == r.MemberId));
}
