using Cdns.Application.Feature.Dashboard;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Cusdec;

namespace Cdns.Infrastructure.Services.Dashboard;

/// <summary>
/// Builds the master declaration status count query.
/// Each non-disclaimed CusDec whose declarant or consignee company is in the
/// supplied id lists is assigned a rank per side, then the minimum rank across
/// both sides wins (so a CusDec is counted once):
///   0 = Cancelled  — by the shared rule in <see cref="CusDecOutcomes"/>, claimed or not
///   1 = InProgress — claimed by anyone, not completed, not cancelled
///   2 = NotYetClaimed — not claimed, not completed, not cancelled
///   3 = Completed  — completed by anyone, not cancelled
/// </summary>
internal static class MasterDeclarationStatusQuery
{
    internal static IQueryable<MasterDeclarationStatusCounts> Build(
        CdnsDbContext db,
        CusDecFinishingRules rules,
        IReadOnlyList<int> declCompanyIds,
        IReadOnlyList<int> consCompanyIds)
    {
        var declRows = CusDecOutcomes.For(db, rules, db.CusDecs
                .Where(c =>
                    c.DeclarantCompanyId.HasValue &&
                    declCompanyIds.Contains(c.DeclarantCompanyId.Value) &&
                    c.DeclarantDisclaimedById == null))
            .Select(x => new
            {
                x.CusDec.CusDecId,
                Rank = x.CountsAsExit == false ? 0
                     : x.CusDec.DeclarantCompletedById != null ? 3
                     : x.CusDec.DeclarantClaimedById != null ? 1
                     : 2,
            });

        var consRows = CusDecOutcomes.For(db, rules, db.CusDecs
                .Where(c =>
                    c.ConsigneeCompanyId.HasValue &&
                    consCompanyIds.Contains(c.ConsigneeCompanyId.Value) &&
                    c.ConsigneeDisclaimedById == null))
            .Select(x => new
            {
                x.CusDec.CusDecId,
                Rank = x.CountsAsExit == false ? 0
                     : x.CusDec.ConsigneeCompletedById != null ? 3
                     : x.CusDec.ConsigneeClaimedById != null ? 1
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
