using Cdns.Application.Feature.Cusdec;

namespace Cdns.Application.Feature.Dashboard;

/// <summary>
/// One declaration the member claimed or completed, reduced to what the member
/// clearance card needs. <see cref="LatestRule"/> is the same completion-rule match
/// the rest of the dashboard uses for "exited". <see cref="FirstExitAt"/> is the
/// earliest dated status row that matches an exit rule.
/// </summary>
public sealed record MemberClearanceInput(
    DateTime? RegisteredAt,
    CompletionRuleMatch? LatestRule,
    DateTime? FirstExitAt);

/// <summary>
/// Member-only clearance time for the "Total clearances" card. Pure: the Infrastructure
/// query loads the member's declarations and calls this type.
/// <list type="bullet">
/// <item>Only declarations that currently count as exited (newest rule match is an exit).</item>
/// <item>Time = registration to the first exit row. Rows are the caller's responsibility
/// to scope; each input is one declaration, so each counts once.</item>
/// <item>Skipped, and not counted in the total or the declaration count: no registration
/// date, no dated exit row, or an exit earlier than registration.</item>
/// <item>The average is rounded to two places (as the Master card does). The total is
/// rounded to one place, once, from the unrounded times.</item>
/// </list>
/// </summary>
public static class MemberClearances
{
    /// <param name="items">One entry per declaration.</param>
    /// <param name="averageDecimals">
    /// Places the average is rounded to. The member card uses 2; the master card uses 1.
    /// The total is always rounded to 1 place, from the unrounded times.
    /// </param>
    public static MemberClearanceSummary Build(IEnumerable<MemberClearanceInput> items, int averageDecimals = 2)
    {
        var hours = new List<double>();
        foreach (var item in items)
        {
            if (item.LatestRule is not { CountsAsExit: true }) continue;
            if (item.RegisteredAt is not { } registered) continue;
            if (item.FirstExitAt is not { } exit) continue;
            var span = exit - registered;
            if (span < TimeSpan.Zero) continue;
            hours.Add(span.TotalHours);
        }

        if (hours.Count == 0)
            return new MemberClearanceSummary(null, 0, 0);

        return new MemberClearanceSummary(
            AvgClearanceHours: Math.Round(hours.Average(), averageDecimals),
            TotalHours: Math.Round(hours.Sum(), 1),
            Declarations: hours.Count);
    }
}
