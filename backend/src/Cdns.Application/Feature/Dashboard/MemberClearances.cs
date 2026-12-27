namespace Cdns.Application.Feature.Dashboard;

/// <summary>
/// Rounding for the "Total clearances" cards. The database picks the declarations and adds
/// up their registration→exit times; see MemberClearanceQuery in Infrastructure.
/// </summary>
public static class MemberClearances
{
    /// <param name="declarations">How many declarations gave a time.</param>
    /// <param name="hours">The unrounded sum of those times.</param>
    /// <param name="averageDecimals">
    /// Places the average is rounded to. The member card uses 2; the master card uses 1.
    /// The total is always rounded to 1 place. Both come from the unrounded sum.
    /// </param>
    public static MemberClearanceSummary Summarise(int declarations, double hours, int averageDecimals = 2) =>
        declarations == 0
            ? new MemberClearanceSummary(null, 0, 0)
            : new MemberClearanceSummary(
                AvgClearanceHours: Math.Round(hours / declarations, averageDecimals),
                TotalHours: Math.Round(hours, 1),
                Declarations: declarations);
}
