using Cdns.Application.Interfaces;

namespace Cdns.Application.Feature.Dashboard;

/// <summary>
/// Monthly count of CusDecs completed by one member, for the member dashboard's
/// "Performance annually" card. Pure and database-free: the Infrastructure query
/// loads completion timestamps and this type buckets them by Asia/Colombo month.
/// It does not replace <see cref="DashboardCalculator.MonthlyCompleted"/>, which
/// the Master dashboard still uses.
/// </summary>
public static class MemberCompletionMonthly
{
    /// <summary>
    /// UTC bounds <c>[FromUtc, ToUtc)</c> of a Colombo calendar year, for the
    /// database filter. Both values are <see cref="DateTimeKind.Utc"/> so Npgsql
    /// accepts them as timestamptz parameters.
    /// </summary>
    public static (DateTime FromUtc, DateTime ToUtc) YearBoundsUtc(int year)
    {
        var from = SriLankaTime.FromColomboToUtc(new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Unspecified));
        var to = SriLankaTime.FromColomboToUtc(new DateTime(year + 1, 1, 1, 0, 0, 0, DateTimeKind.Unspecified));
        return (DateTime.SpecifyKind(from, DateTimeKind.Utc), DateTime.SpecifyKind(to, DateTimeKind.Utc));
    }

    /// <summary>
    /// Counts each CusDec once, at its earliest completion for this member, in the
    /// Colombo month of that completion. Returns all twelve months for the year.
    /// </summary>
    /// <param name="completions">
    /// One entry per member completion (a CusDec can appear twice when the member
    /// completed both sides). Times are UTC.
    /// </param>
    public static IReadOnlyList<MonthlyCompletedPoint> Build(
        IEnumerable<(long CusDecId, DateTime CompletedUtc)> completions, int year)
    {
        var counts = new int[12];
        var earliestPerCusDec = completions
            .GroupBy(c => c.CusDecId)
            .Select(g => g.Min(c => c.CompletedUtc));

        foreach (var at in earliestPerCusDec)
        {
            var local = SriLankaTime.ToColombo(at);
            if (local.Year == year)
                counts[local.Month - 1]++;
        }

        return Enumerable.Range(1, 12)
            .Select(m => new MonthlyCompletedPoint(m, counts[m - 1]))
            .ToList();
    }
}
