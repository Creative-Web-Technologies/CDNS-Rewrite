using Cdns.Application.Feature.Dashboard;
using Cdns.Infrastructure.Persistence;

namespace Cdns.Infrastructure.Services.Dashboard;

/// <summary>
/// Builds the master declaration status count query.
/// Each non-disclaimed CusDec whose declarant or consignee company is in the
/// supplied id lists is assigned a rank per side, then the minimum rank across
/// both sides wins (so a CusDec is counted once):
///   0 = Cancelled  — HasCancelledStatus, whether claimed or not
///   1 = InProgress — claimed by anyone, not completed, not cancelled
///   2 = NotYetClaimed — not claimed, not completed, not cancelled
///   3 = Completed  — completed by anyone, not cancelled
/// </summary>
internal static class MasterDeclarationStatusQuery
{
    internal static IQueryable<MasterDeclarationStatusCounts> Build(
        CdnsDbContext db,
        IReadOnlyList<int> declCompanyIds,
        IReadOnlyList<int> consCompanyIds)
    {
        var cancelledPred = CusDecSpecifications.HasCancelledStatus(db);

        var declRows = db.CusDecs
            .Where(c =>
                c.DeclarantCompanyId.HasValue &&
                declCompanyIds.Contains(c.DeclarantCompanyId.Value) &&
                c.DeclarantDisclaimedById == null)
            .Select(c => new
            {
                c.CusDecId,
                c.DeclarantClaimedById,
                c.DeclarantCompletedById,
                IsCancelled = db.CusDecs.Where(cc => cc.CusDecId == c.CusDecId).Any(cancelledPred),
            })
            .Select(x => new
            {
                x.CusDecId,
                Rank = x.IsCancelled ? 0
                     : x.DeclarantCompletedById != null ? 3
                     : x.DeclarantClaimedById != null ? 1
                     : 2,
            });

        var consRows = db.CusDecs
            .Where(c =>
                c.ConsigneeCompanyId.HasValue &&
                consCompanyIds.Contains(c.ConsigneeCompanyId.Value) &&
                c.ConsigneeDisclaimedById == null)
            .Select(c => new
            {
                c.CusDecId,
                c.ConsigneeClaimedById,
                c.ConsigneeCompletedById,
                IsCancelled = db.CusDecs.Where(cc => cc.CusDecId == c.CusDecId).Any(cancelledPred),
            })
            .Select(x => new
            {
                x.CusDecId,
                Rank = x.IsCancelled ? 0
                     : x.ConsigneeCompletedById != null ? 3
                     : x.ConsigneeClaimedById != null ? 1
                     : 2,
            });

        IQueryable<int> minRankQuery;
        if (declCompanyIds.Count > 0 && consCompanyIds.Count > 0)
            minRankQuery = declRows.Concat(consRows)
                .GroupBy(r => r.CusDecId)
                .Select(g => g.Min(r => r.Rank));
        else if (declCompanyIds.Count > 0)
            minRankQuery = declRows
                .GroupBy(r => r.CusDecId)
                .Select(g => g.Min(r => r.Rank));
        else
            minRankQuery = consRows
                .GroupBy(r => r.CusDecId)
                .Select(g => g.Min(r => r.Rank));

        return minRankQuery
            .GroupBy(_ => 1)
            .Select(g => new MasterDeclarationStatusCounts(
                Cancelled:     g.Sum(r => r == 0 ? 1 : 0),
                InProgress:    g.Sum(r => r == 1 ? 1 : 0),
                NotYetClaimed: g.Sum(r => r == 2 ? 1 : 0),
                Completed:     g.Sum(r => r == 3 ? 1 : 0)));
    }
}
