using Cdns.Application.Feature.Dashboard;

namespace Cdns.Application.Tests;

/// <summary>
/// Rounding on the "Total clearances" cards. Which declarations count, and their times, are
/// tested against the query: CusDecOutcomeTests, MemberClearanceCardTests and
/// CompanyClearanceCardTests.
/// </summary>
public class MemberClearancesTests
{
    [Fact]
    public void Average_and_total_are_correct() =>
        Assert.Equal(new MemberClearanceSummary(15.0, 30.0, 2), MemberClearances.Summarise(2, 30));

    [Fact]
    public void Member_card_rounds_the_average_to_two_places_and_the_total_to_one() =>
        Assert.Equal(new MemberClearanceSummary(10.04, 20.1, 2), MemberClearances.Summarise(2, 20.08));

    [Fact]
    public void Master_card_rounds_the_average_to_one_place_from_the_unrounded_sum() =>
        Assert.Equal(new MemberClearanceSummary(10.0, 20.1, 2),
            MemberClearances.Summarise(2, 20.08, averageDecimals: 1));

    [Fact]
    public void No_declarations_gives_zero_and_no_average() =>
        Assert.Equal(new MemberClearanceSummary(null, 0, 0), MemberClearances.Summarise(0, 0));
}
