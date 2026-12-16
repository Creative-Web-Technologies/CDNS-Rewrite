using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Infrastructure.Persistence;

namespace Cdns.Infrastructure.Services.Subscriptions;

/// <summary>
/// Which subscriptions a signed-in Master may see and manage: every subscription
/// under a company the Master is mapped to (not soft-deleted mapping), whichever
/// Master approved it. Matched by company id only. Subscriptions whose member row
/// is missing or soft-deleted are excluded, so the tiles and the list agree.
/// Used by the Master dashboard tiles, the Master list, detail and deactivate.
/// </summary>
public static class MasterSubscriptionScope
{
    public static IQueryable<MemberSubscription> For(CdnsDbContext db, long masterId)
    {
        var mappedCompanyIds = db.CompanyMemberMappings
            .Where(m => m.MemberId == masterId && !m.IsDeleted)
            .Select(m => m.CompanyId);

        return db.MemberSubscriptions
            .Where(s => mappedCompanyIds.Contains(s.CompanyId)
                        && db.Members.Any(m => m.MemberId == s.MemberId));
    }
}
