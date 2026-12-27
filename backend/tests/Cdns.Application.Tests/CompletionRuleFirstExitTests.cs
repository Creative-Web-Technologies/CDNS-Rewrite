using Cdns.Application.Feature.Cusdec;

namespace Cdns.Application.Tests;

/// <summary>
/// <see cref="CompletionRuleSet.FirstExitAt"/>: the earliest dated row that matches an
/// exit rule. Non-exit matches, undated rows and office scope are ignored.
/// </summary>
public class CompletionRuleFirstExitTests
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
    public void Earliest_exit_row_is_used_when_several_match()
    {
        var at = SeedRules().FirstExitAt([("Totally exited", T3), ("Totally exited", T2)], null);

        Assert.Equal(T2, at);
    }

    [Fact]
    public void Non_exit_matches_are_ignored()
    {
        var at = SeedRules().FirstExitAt([("Cancelled", T1), ("Totally exited", T2)], null);

        Assert.Equal(T2, at);
    }

    [Fact]
    public void Undated_exit_rows_cannot_give_a_time()
    {
        var rules = SeedRules();

        Assert.Equal(T2, rules.FirstExitAt([("Totally exited", null), ("Totally exited", T2)], null));
        Assert.Null(rules.FirstExitAt([("Totally exited", null)], null));
    }

    [Fact]
    public void Null_when_no_row_matches_an_exit_rule()
    {
        Assert.Null(SeedRules().FirstExitAt([("Registered", T1), ("Cancelled", T2)], null));
    }

    [Fact]
    public void Office_scoped_exit_rule_applies_only_to_its_office()
    {
        var rules = new CompletionRuleSet([new CompletionRule("Totally exited", "COL", true)]);

        Assert.Equal(T1, rules.FirstExitAt([("Totally exited", T1)], "col"));
        Assert.Null(rules.FirstExitAt([("Totally exited", T1)], "CMB"));
    }
}
