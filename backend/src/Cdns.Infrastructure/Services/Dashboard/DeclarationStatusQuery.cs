using Cdns.Application.Feature.Dashboard;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Cusdec;

namespace Cdns.Infrastructure.Services.Dashboard;

/// <summary>
/// Builds the complete member declaration status count query.
/// Called by MemberDashboardService and the SQL translation test.
/// Cancelled comes from the shared rule in <see cref="CusDecOutcomes"/>.
/// Rank: 0=Cancelled, 1=InProgress, 2=Completed. MIN wins across both sides.
/// </summary>
internal static class DeclarationStatusQuery
{
    /// <summary>
    /// Returns the complete count query. Each row in the result set is the
    /// final aggregated &lt;Cancelled, InProgress, Completed&gt; triple (at most one
    /// row; use FirstOrDefaultAsync). The GROUP BY 1 + SUM are included here so
    /// neither the service nor the translation test duplicates that logic.
    /// </summary>
    internal static IQueryable<DeclarationStatusCounts> Build(
        CdnsDbContext db,
        CusDecFinishingRules rules,
        long memberId,
        IReadOnlyList<int> declCompanyIds,
        IReadOnlyList<int> consCompanyIds)
    {
        // Declarant side: completed by me (rank 2), claimed by me and open (rank 1),
        // or claimed/completed by me and cancelled (rank 0, wins via MIN).
        var declRows = CusDecOutcomes.For(db, rules, db.CusDecs
                .Where(c =>
                    c.DeclarantCompanyId.HasValue &&
                    declCompanyIds.Contains(c.DeclarantCompanyId.Value) &&
                    c.DeclarantDisclaimedById == null &&
                    (c.DeclarantCompletedById == memberId || c.DeclarantClaimedById == memberId)))
            .Where(x =>
                x.CusDec.DeclarantCompletedById == memberId ||
                x.CusDec.DeclarantCompletedById == null ||
                x.CountsAsExit == false)
            .Select(x => new
            {
                x.CusDec.CusDecId,
                Rank = x.CountsAsExit == false ? 0 : x.CusDec.DeclarantCompletedById == memberId ? 2 : 1,
            });

        // Consignee side — same rank rules.
        var consRows = CusDecOutcomes.For(db, rules, db.CusDecs
                .Where(c =>
                    c.ConsigneeCompanyId.HasValue &&
                    consCompanyIds.Contains(c.ConsigneeCompanyId.Value) &&
                    c.ConsigneeDisclaimedById == null &&
                    (c.ConsigneeCompletedById == memberId || c.ConsigneeClaimedById == memberId)))
            .Where(x =>
                x.CusDec.ConsigneeCompletedById == memberId ||
                x.CusDec.ConsigneeCompletedById == null ||
                x.CountsAsExit == false)
            .Select(x => new
            {
                x.CusDec.CusDecId,
                Rank = x.CountsAsExit == false ? 0 : x.CusDec.ConsigneeCompletedById == memberId ? 2 : 1,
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
            .Select(g => new DeclarationStatusCounts(
                InProgress: g.Sum(r => r == 1 ? 1 : 0),
                Completed:  g.Sum(r => r == 2 ? 1 : 0),
                Cancelled:  g.Sum(r => r == 0 ? 1 : 0)));
    }
}
