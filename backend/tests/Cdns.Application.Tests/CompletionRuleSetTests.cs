using Cdns.Application.Feature.Cusdec;

namespace Cdns.Application.Tests;

/// <summary>
/// The shared completion rule, evaluated without a database. Covers the approved
/// matrix: case and surrounding spaces, exact (not "contains") matching, a newly
/// inserted rule value, cancelled as a match but not an exit, newest-match-wins,
/// office scope, and undated rows.
/// </summary>
public class CompletionRuleSetTests
{
    private static readonly DateTime T1 = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime T2 = T1.AddDays(1);
    private static readonly DateTime T3 = T1.AddDays(2);

    private static CompletionRuleSet SeedRules() => new(
    [
        new CompletionRule("700", "", true),
        new CompletionRule("Totally exited", "", true),
        new CompletionRule("900", "", false),
        new CompletionRule("Cancelled", "", false),
    ]);

    [Fact]
    public void Matches_ignoring_case_and_surrounding_spaces()
    {
        var m = SeedRules().Evaluate([("  totally EXITED ", T1)], null);
        Assert.NotNull(m);
        Assert.True(m!.CountsAsExit);
    }

    [Theory]
    [InlineData("700", true)]
    [InlineData("900", false)]
    public void Number_rules_still_match_until_they_are_removed(string status, bool countsAsExit)
    {
        var m = SeedRules().Evaluate([(status, T1)], null);
        Assert.Equal(countsAsExit, m!.CountsAsExit);
    }

    [Fact]
    public void Partially_exited_does_not_match_totally_exited()
    {
        Assert.Null(SeedRules().Evaluate([("Partially exited", T1)], null));
    }

    [Fact]
    public void Match_is_exact_not_contains()
    {
        Assert.Null(SeedRules().Evaluate([("Totally exited - reversed", T1)], null));
        Assert.Null(SeedRules().Evaluate([("7001", T1)], null));
    }

    [Fact]
    public void Newly_inserted_rule_value_matches_without_code_change()
    {
        var before = SeedRules();
        Assert.Null(before.Evaluate([("Left port", T1)], null));

        var after = new CompletionRuleSet(
        [
            new CompletionRule("Totally exited", "", true),
            new CompletionRule("Left port", "", true),
        ]);
        var m = after.Evaluate([("Left port", T1)], null);
        Assert.NotNull(m);
        Assert.True(m!.CountsAsExit);
    }

    [Fact]
    public void Cancelled_is_a_match_but_not_an_exit()
    {
        var m = SeedRules().Evaluate([("Cancelled", T1)], null);
        Assert.NotNull(m);
        Assert.False(m!.CountsAsExit);
    }

    [Fact]
    public void Newest_matching_row_decides_exit()
    {
        // Exit first, then a cancellation: the cancellation is newest, so not exited.
        var cancelledLast = SeedRules().Evaluate([("Totally exited", T1), ("Cancelled", T2)], null);
        Assert.False(cancelledLast!.CountsAsExit);

        // Cancellation first, then exit: exited.
        var exitLast = SeedRules().Evaluate([("Cancelled", T1), ("Totally exited", T2)], null);
        Assert.True(exitLast!.CountsAsExit);
    }

    [Fact]
    public void Later_non_matching_status_does_not_undo_an_exit()
    {
        var m = SeedRules().Evaluate([("Totally exited", T1), ("Registered", T3)], null);
        Assert.NotNull(m);
        Assert.True(m!.CountsAsExit);
        Assert.Equal(T1, m.At);
    }

    [Fact]
    public void Office_specific_rule_applies_only_to_its_office()
    {
        var rules = new CompletionRuleSet([new CompletionRule("EX", "COL", true)]);
        Assert.NotNull(rules.Evaluate([("EX", T1)], "COL"));
        Assert.NotNull(rules.Evaluate([("EX", T1)], " col "));
        Assert.Null(rules.Evaluate([("EX", T1)], "KTM"));
        Assert.Null(rules.Evaluate([("EX", T1)], null));
    }

    [Fact]
    public void Office_specific_false_rule_overrides_default_true_rule_for_that_office()
    {
        // Matching rules are combined with AND: an office row that says "not an exit"
        // turns off the default "exit" for that office.
        var rules = new CompletionRuleSet(
        [
            new CompletionRule("Totally exited", "", true),
            new CompletionRule("Totally exited", "COL", false),
        ]);
        Assert.False(rules.Evaluate([("Totally exited", T1)], "COL")!.CountsAsExit);
        Assert.True(rules.Evaluate([("Totally exited", T1)], "KTM")!.CountsAsExit);
    }

    [Fact]
    public void Undated_match_still_allows_completion()
    {
        var m = SeedRules().Evaluate([("Totally exited", null)], null);
        Assert.NotNull(m);
        Assert.True(m!.CountsAsExit);
        Assert.Null(m.At);
    }

    [Fact]
    public void Empty_or_unmatched_status_returns_null()
    {
        Assert.Null(SeedRules().Evaluate([(null, T1), ("", T1), ("Registered", T1)], null));
        Assert.Null(SeedRules().Evaluate([], null));
    }
}
