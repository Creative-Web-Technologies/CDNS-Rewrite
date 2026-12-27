using Cdns.Application.Feature.Dashboard;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Cusdec;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Services.Dashboard;

/// <summary>
/// Master "Performance annually": CusDecs completed on a side that belongs to one of the
/// master's companies (matched by company id), each counted once at its earliest counting
/// completion, bucketed by Asia/Colombo month.
/// <list type="bullet">
/// <item>Only the declarant or consignee side whose company id is in <c>companyIds</c>.</item>
/// <item>A side that is disclaimed is ignored.</item>
/// <item>Any member's completion counts (including the master's own), and completions by
/// members who were later removed from the company are kept.</item>
/// <item>Not filtered by current subscriptions: past completions stay counted.</item>
/// <item>A reopened side has its completed id and date cleared, so it does not count.</item>
/// </list>
/// Plain EF Core LINQ, no raw SQL.
/// </summary>
internal static class CompanyCompletionQuery
{
    /// <summary>One CusDec and its earliest counting completion (UTC).</summary>
    internal sealed record CompletionRow(long CusDecId, DateTime CompletedUtc);

    public static async Task<IReadOnlyList<MonthlyCompletedPoint>> MonthlyAsync(
        CdnsDbContext db, IReadOnlyList<int> companyIds, int year, CancellationToken ct)
    {
        if (companyIds.Count == 0)
            return MemberCompletionMonthly.Build(Array.Empty<(long CusDecId, DateTime CompletedUtc)>(), year);

        var rows = await YearQuery(db, companyIds, year).ToListAsync(ct);
        return MemberCompletionMonthly.Build(
            rows.Select(r => (r.CusDecId, r.CompletedUtc)), year);
    }

    /// <summary>
    /// Master "Weekly comparison" (Completed): the same completions as <see cref="MonthlyAsync"/>,
    /// bucketed into the four 7-day Colombo windows ending on <paramref name="today"/>.
    /// </summary>
    public static async Task<IReadOnlyList<WeeklyPoint>> WeeklyAsync(
        CdnsDbContext db, IReadOnlyList<int> companyIds, DateOnly today, CancellationToken ct, int weeks = 4)
    {
        if (companyIds.Count == 0)
            return MemberCompletionWeekly.Build(Array.Empty<(long CusDecId, DateTime CompletedUtc)>(), today, weeks);

        var rows = await WeeklyQuery(db, companyIds, today, weeks).ToListAsync(ct);
        return MemberCompletionWeekly.Build(
            rows.Select(r => (r.CusDecId, r.CompletedUtc)), today, weeks);
    }

    /// <summary>
    /// The composed query: one row per CusDec whose earliest counting completion falls
    /// inside the Colombo year. Exposed so tests can translate the production query to SQL.
    /// </summary>
    internal static IQueryable<CompletionRow> YearQuery(
        CdnsDbContext db, IReadOnlyList<int> companyIds, int year)
    {
        var (fromUtc, toUtc) = MemberCompletionMonthly.YearBoundsUtc(year);
        return EarliestCompletions(db, companyIds, fromUtc, toUtc);
    }

    /// <summary>
    /// The composed query for the weekly card: one row per CusDec whose earliest counting
    /// completion falls inside the four windows. Exposed so tests can translate it to SQL.
    /// </summary>
    internal static IQueryable<CompletionRow> WeeklyQuery(
        CdnsDbContext db, IReadOnlyList<int> companyIds, DateOnly today, int weeks = 4)
    {
        var (fromUtc, toUtc) = MemberCompletionWeekly.WindowBoundsUtc(today, weeks);
        return EarliestCompletions(db, companyIds, fromUtc, toUtc);
    }

    /// <summary>
    /// Master "Total clearances": the same completed sides as Performance annually, all time,
    /// timed by the shared clearance query. The average has one decimal.
    /// </summary>
    public static async Task<MemberClearanceSummary> ClearancesAsync(
        CdnsDbContext db, CusDecFinishingRules rules, IReadOnlyList<int> companyIds, CancellationToken ct) =>
        companyIds.Count == 0
            ? MemberClearances.Summarise(0, 0)
            : await MemberClearanceQuery.SummariseAsync(
                db, rules, CompletedFor(db, companyIds), ct, averageDecimals: 1);

    /// <summary>
    /// The CusDecs completed on a side that belongs to one of the companies and is not
    /// disclaimed. Each is one row, so it counts once even if both sides are completed.
    /// </summary>
    internal static IQueryable<CusDec> CompletedFor(CdnsDbContext db, IReadOnlyList<int> companyIds) =>
        db.CusDecs.Where(c =>
            (c.DeclarantCompanyId != null
                && companyIds.Contains(c.DeclarantCompanyId.Value)
                && c.DeclarantDisclaimedById == null
                && c.DeclarantCompletedDateTime != null)
            || (c.ConsigneeCompanyId != null
                && companyIds.Contains(c.ConsigneeCompanyId.Value)
                && c.ConsigneeDisclaimedById == null
                && c.ConsigneeCompletedDateTime != null));

    /// <summary>
    /// Shared by the year and weekly queries. The side filters have only an upper bound
    /// (<paramref name="toUtc"/>): a CusDec's earliest completion may fall before
    /// <paramref name="fromUtc"/>, and it must be seen to decide that. The lower bound is
    /// applied after grouping, on the earliest completion.
    /// </summary>
    private static IQueryable<CompletionRow> EarliestCompletions(
        CdnsDbContext db, IReadOnlyList<int> companyIds, DateTime fromUtc, DateTime toUtc)
    {
        var declarant = db.CusDecs
            .Where(c => c.DeclarantCompanyId != null
                     && companyIds.Contains(c.DeclarantCompanyId.Value)
                     && c.DeclarantDisclaimedById == null
                     && c.DeclarantCompletedDateTime != null
                     && c.DeclarantCompletedDateTime < toUtc)
            .Select(c => new { c.CusDecId, At = c.DeclarantCompletedDateTime!.Value });

        var consignee = db.CusDecs
            .Where(c => c.ConsigneeCompanyId != null
                     && companyIds.Contains(c.ConsigneeCompanyId.Value)
                     && c.ConsigneeDisclaimedById == null
                     && c.ConsigneeCompletedDateTime != null
                     && c.ConsigneeCompletedDateTime < toUtc)
            .Select(c => new { c.CusDecId, At = c.ConsigneeCompletedDateTime!.Value });

        // Lower bound on the group (HAVING), so the projection is the last step.
        return declarant.Concat(consignee)
            .GroupBy(x => x.CusDecId)
            .Where(g => g.Min(x => x.At) >= fromUtc)
            .Select(g => new CompletionRow(g.Key, g.Min(x => x.At)));
    }
}
