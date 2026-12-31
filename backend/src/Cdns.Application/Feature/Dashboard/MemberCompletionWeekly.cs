using Cdns.Application.Interfaces;

namespace Cdns.Application.Feature.Dashboard;

/// <summary>
/// Weekly counts for the "Weekly comparison" card: CusDecs completed (by the signed-in
/// member, or by anyone on the master's companies), bucketed into rolling 7-day Colombo
/// windows. Pure and database-free: the Infrastructure query loads completion timestamps
/// and this type applies the window and "earliest completion" rules.
/// </summary>
public static class MemberCompletionWeekly
{
    /// <summary>
    /// UTC bounds <c>[FromUtc, ToUtc)</c> covering every window: from Colombo midnight
    /// of the oldest window's first day, to Colombo midnight after <paramref name="today"/>.
    /// Both values are <see cref="DateTimeKind.Utc"/> so Npgsql accepts them as timestamptz.
    /// </summary>
    public static (DateTime FromUtc, DateTime ToUtc) WindowBoundsUtc(DateOnly today, int weeks = 4)
    {
        var oldestStart = today.AddDays(-6 - 7 * (weeks - 1));
        var from = SriLankaTime.FromColomboToUtc(oldestStart.ToDateTime(TimeOnly.MinValue));
        var to = SriLankaTime.FromColomboToUtc(today.AddDays(1).ToDateTime(TimeOnly.MinValue));
        return (DateTime.SpecifyKind(from, DateTimeKind.Utc), DateTime.SpecifyKind(to, DateTimeKind.Utc));
    }

    /// <summary>
    /// Counts each CusDec once, at its earliest completion for this member (so a CusDec
    /// completed on both sides counts once), in the Colombo day of that completion.
    /// Returns the four 7-day windows ending on <paramref name="today"/>, oldest first.
    /// </summary>
    /// <param name="completions">
    /// One entry per member completion, with UTC times. Completions after the newest
    /// window are ignored; earlier ones still decide a CusDec's "earliest" moment.
    /// </param>
    public static IReadOnlyList<WeeklyPoint> Build(
        IEnumerable<(long CusDecId, DateTime CompletedUtc)> completions,
        DateOnly today,
        int weeks = 4)
    {
        var completedDays = completions
            .GroupBy(c => c.CusDecId)
            .Select(g => g.Min(c => c.CompletedUtc))
            .Select(at => DateOnly.FromDateTime(SriLankaTime.ToColombo(at)))
            .ToList();

        var points = new List<WeeklyPoint>(weeks);
        for (var k = weeks - 1; k >= 0; k--)
        {
            var weekStart = today.AddDays(-6 - 7 * k);
            var weekEnd = weekStart.AddDays(6);
            var count = completedDays.Count(d => d >= weekStart && d <= weekEnd);
            points.Add(new WeeklyPoint(weekStart, count));
        }
        return points;
    }
}
