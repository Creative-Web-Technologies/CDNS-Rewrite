using Cdns.Application.Feature.Cusdec;
using Cdns.Application.Feature.Dashboard;

namespace Cdns.Application.Tests;

/// <summary>
/// The member "Total clearances" card: registration to first exit row, exited only,
/// skip rules, average and total rounding. Also checks that the Master calculator
/// still works from status events, so the member rule did not leak into it.
/// </summary>
public class MemberClearancesTests
{
    private static readonly DateTime Reg = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    private static MemberClearanceInput Exited(double hours) =>
        new(Reg, new CompletionRuleMatch(true, Reg.AddHours(hours)), Reg.AddHours(hours));

    [Fact]
    public void Counts_only_declarations_that_currently_count_as_exited()
    {
        var items = new[]
        {
            Exited(10),
            new MemberClearanceInput(Reg, new CompletionRuleMatch(false, Reg.AddHours(5)), Reg.AddHours(5)),
            new MemberClearanceInput(Reg, null, null),
        };

        var summary = MemberClearances.Build(items);

        Assert.Equal(1, summary.Declarations);
        Assert.Equal(10.0, summary.AvgClearanceHours);
        Assert.Equal(10.0, summary.TotalHours);
    }

    [Fact]
    public void Average_and_total_are_correct()
    {
        var summary = MemberClearances.Build([Exited(10), Exited(20)]);

        Assert.Equal(2, summary.Declarations);
        Assert.Equal(15.0, summary.AvgClearanceHours);
        Assert.Equal(30.0, summary.TotalHours);
    }

    [Fact]
    public void Total_is_rounded_once_at_the_end_not_per_declaration()
    {
        // Raw sum 20.08 rounds to 20.1. Rounding each 10.04 first would give 20.0.
        var summary = MemberClearances.Build([Exited(10.04), Exited(10.04)]);

        Assert.Equal(20.1, summary.TotalHours);
        Assert.Equal(10.04, summary.AvgClearanceHours);
    }

    [Fact]
    public void Missing_registration_is_skipped()
    {
        var item = new MemberClearanceInput(null, new CompletionRuleMatch(true, Reg),
            Reg.AddHours(3));

        var summary = MemberClearances.Build([item]);

        Assert.Equal(0, summary.Declarations);
        Assert.Equal(0.0, summary.TotalHours);
        Assert.Null(summary.AvgClearanceHours);
    }

    [Fact]
    public void Exit_earlier_than_registration_is_skipped()
    {
        var item = new MemberClearanceInput(Reg, new CompletionRuleMatch(true, Reg.AddHours(-5)),
            Reg.AddHours(-5));

        var summary = MemberClearances.Build([item, Exited(4)]);

        Assert.Equal(1, summary.Declarations);
        Assert.Equal(4.0, summary.TotalHours);
    }

    [Fact]
    public void Exited_without_a_dated_exit_row_is_skipped()
    {
        var item = new MemberClearanceInput(Reg, new CompletionRuleMatch(true, null), null);

        var summary = MemberClearances.Build([item]);

        Assert.Equal(0, summary.Declarations);
        Assert.Null(summary.AvgClearanceHours);
    }

    [Fact]
    public void No_declarations_gives_zero_and_null_average()
    {
        var summary = MemberClearances.Build([]);

        Assert.Equal(0, summary.Declarations);
        Assert.Equal(0.0, summary.TotalHours);
        Assert.Null(summary.AvgClearanceHours);
    }

    [Fact]
    public void Master_calculator_still_uses_first_status_event_without_registration()
    {
        // Master rule: first status event to exit, no registration date needed.
        var cusDec = new CusDecView(
            RegisteredAt: null,
            Events:
            [
                new StatusEvent("Registered", Reg, 1),
                new StatusEvent(DashboardCalculator.ExitedStatus, Reg.AddHours(10), 2),
            ],
            LatestRule: new CompletionRuleMatch(true, Reg.AddHours(10)));

        var clearances = DashboardCalculator.Clearances([cusDec]);

        Assert.Equal(1, clearances.TotalExited);
        Assert.Equal(10.0, clearances.AvgClearanceHours);
    }
}
