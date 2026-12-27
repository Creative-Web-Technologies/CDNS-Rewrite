using Cdns.Application.Feature.Dashboard;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Cusdec;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Services.Dashboard;

/// <summary>
/// Member-only clearance time for the member dashboard's "Total clearances" card.
/// Rules:
/// <list type="bullet">
/// <item>Declarations the signed-in member claimed or completed, on either side.
/// A side that is disclaimed is ignored (a declaration disclaimed on one side can
/// still count through the other side).</item>
/// <item>Not filtered by current subscriptions. Each declaration is one row, so it
/// counts once even if the member claimed or completed both sides.</item>
/// <item>Only declarations that are exited now, by the shared rule in
/// <see cref="CusDecOutcomes"/>. Time runs from the registration date to the first dated
/// exit row, in either status table.</item>
/// <item>Skipped: no registration date, no dated exit row, or an exit earlier than
/// registration.</item>
/// </list>
/// The database adds up the times and returns one row. Plain EF Core LINQ, no raw SQL.
/// </summary>
internal static class MemberClearanceQuery
{
    public static async Task<MemberClearanceSummary> LoadAsync(
        CdnsDbContext db, CusDecFinishingRules rules, long memberId, CancellationToken ct)
    {
        var declarations = db.CusDecs
            .Where(c =>
                ((c.DeclarantClaimedById == memberId || c.DeclarantCompletedById == memberId)
                    && c.DeclarantDisclaimedById == null)
                || ((c.ConsigneeClaimedById == memberId || c.ConsigneeCompletedById == memberId)
                    && c.ConsigneeDisclaimedById == null));

        return await SummariseAsync(db, rules, declarations, ct);
    }

    /// <summary>The clearance summary of the given declarations, for both clearance cards.</summary>
    internal static async Task<MemberClearanceSummary> SummariseAsync(
        CdnsDbContext db, CusDecFinishingRules rules, IQueryable<CusDec> declarations,
        CancellationToken ct, int averageDecimals = 2)
    {
        var totals = await TotalsQuery(db, rules, declarations).FirstOrDefaultAsync(ct);
        return MemberClearances.Summarise(totals?.Declarations ?? 0, totals?.Hours ?? 0, averageDecimals);
    }

    internal sealed record ClearanceTotals(int Declarations, double Hours);

    /// <summary>One row with the number of times and their sum, or no row when there are none.</summary>
    internal static IQueryable<ClearanceTotals> TotalsQuery(
        CdnsDbContext db, CusDecFinishingRules rules, IQueryable<CusDec> declarations)
    {
        var exits = CusDecOutcomes.FinishingRows(db, rules).Where(r => r.CountsAsExit && r.At != null);

        var times =
            from x in CusDecOutcomes.For(db, rules, declarations.Where(c => c.RegistrationDate != null))
            where x.CountsAsExit == true
            let firstExit = exits.Where(r => r.CusDecId == x.CusDec.CusDecId).Min(r => r.At)
            where firstExit >= x.CusDec.RegistrationDate
            select new { Hours = (firstExit!.Value - x.CusDec.RegistrationDate!.Value).TotalHours };

        return times.GroupBy(_ => 1).Select(g => new ClearanceTotals(g.Count(), g.Sum(t => t.Hours)));
    }
}
