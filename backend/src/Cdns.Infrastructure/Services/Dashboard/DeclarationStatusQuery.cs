using Cdns.Application.Feature.Dashboard;
using Cdns.Infrastructure.Persistence;

namespace Cdns.Infrastructure.Services.Dashboard;

/// <summary>
/// Builds the complete member declaration status count query.
/// Called by MemberDashboardService and the SQL translation test.
/// Cancelled detection uses correlated EXISTS subqueries via HasCancelledStatus.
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
        long memberId,
        IReadOnlyList<int> declCompanyIds,
        IReadOnlyList<int> consCompanyIds)
    {
        var cancelledPred = CusDecSpecifications.HasCancelledStatus(db);

        // Declarant side: completed by me (rank 2), claimed by me and open (rank 1),
        // or claimed/completed by me and cancelled (rank 0, wins via MIN).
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
                // correlated EXISTS via HasCancelledStatus; generates EXISTS on cus_dec_id
                IsCancelled = db.CusDecs.Where(cc => cc.CusDecId == c.CusDecId).Any(cancelledPred),
            })
            .Where(x =>
                x.DeclarantCompletedById == memberId ||
                (x.DeclarantClaimedById == memberId &&
                 (x.DeclarantCompletedById == null || x.IsCancelled)))
            .Select(x => new
            {
                x.CusDecId,
                Rank = x.IsCancelled ? 0 : x.DeclarantCompletedById == memberId ? 2 : 1,
            });

        // Consignee side — same rank rules.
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
            .Where(x =>
                x.ConsigneeCompletedById == memberId ||
                (x.ConsigneeClaimedById == memberId &&
                 (x.ConsigneeCompletedById == null || x.IsCancelled)))
            .Select(x => new
            {
                x.CusDecId,
                Rank = x.IsCancelled ? 0 : x.ConsigneeCompletedById == memberId ? 2 : 1,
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
