using Cdns.Application.Feature.Dashboard;
using Cdns.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Services.Dashboard;

/// <summary>
/// Member-specific CusDec completions for the member dashboard's monthly chart.
/// Rules:
/// <list type="bullet">
/// <item>Only completions made by the signed-in member (<c>*_completed_by_id</c>).
/// Another member's completion on the other side is ignored.</item>
/// <item>A side that is disclaimed is ignored.</item>
/// <item>Not filtered by current subscriptions: past completions stay counted.</item>
/// <item>Filtered to the Colombo year in the database. Each CusDec counts once, at
/// its earliest completion (done in the calculator).</item>
/// </list>
/// Plain EF Core LINQ, no raw SQL.
/// </summary>
internal static class MemberCompletionQuery
{
    public static async Task<IReadOnlyList<MonthlyCompletedPoint>> MonthlyAsync(
        CdnsDbContext db, long memberId, int year, CancellationToken ct)
    {
        var (fromUtc, toUtc) = MemberCompletionMonthly.YearBoundsUtc(year);

        var declarant = await db.CusDecs
            .Where(c => c.DeclarantCompletedById == memberId
                && c.DeclarantDisclaimedById == null
                && c.DeclarantCompletedDateTime >= fromUtc
                && c.DeclarantCompletedDateTime < toUtc)
            .Select(c => new { c.CusDecId, At = c.DeclarantCompletedDateTime!.Value })
            .ToListAsync(ct);

        var consignee = await db.CusDecs
            .Where(c => c.ConsigneeCompletedById == memberId
                && c.ConsigneeDisclaimedById == null
                && c.ConsigneeCompletedDateTime >= fromUtc
                && c.ConsigneeCompletedDateTime < toUtc)
            .Select(c => new { c.CusDecId, At = c.ConsigneeCompletedDateTime!.Value })
            .ToListAsync(ct);

        var completions = declarant
            .Select(x => (x.CusDecId, x.At))
            .Concat(consignee.Select(x => (x.CusDecId, x.At)));

        return MemberCompletionMonthly.Build(completions, year);
    }
}
