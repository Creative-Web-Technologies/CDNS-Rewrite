using Cdns.Application.Feature.Dashboard;

namespace Cdns.Application.Tests;

public class MemberCompletionMonthlyTests
{
    private static int Count(IReadOnlyList<MonthlyCompletedPoint> months, int month) =>
        months.Single(m => m.Month == month).Count;

    [Fact]
    public void Returns_all_twelve_months_and_counts_completion_in_its_colombo_month()
    {
        var months = MemberCompletionMonthly.Build(
            [(1L, new DateTime(2026, 2, 10, 10, 0, 0, DateTimeKind.Utc))], 2026);

        Assert.Equal(12, months.Count);
        Assert.Equal(1, Count(months, 2));
        Assert.Equal(0, Count(months, 1));
    }

    [Fact]
    public void Previous_year_completions_are_excluded()
    {
        var completions = new[] { (1L, new DateTime(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc)) };

        var months2026 = MemberCompletionMonthly.Build(completions, 2026);
        var months2025 = MemberCompletionMonthly.Build(completions, 2025);

        Assert.All(months2026, m => Assert.Equal(0, m.Count));
        Assert.Equal(1, Count(months2025, 6));
    }

    [Fact]
    public void Utc_31_Dec_20h_is_January_in_Colombo()
    {
        // 31 Dec 20:00 UTC is 1 Jan 01:30 in Asia/Colombo (UTC+05:30).
        var at = new DateTime(2026, 12, 31, 20, 0, 0, DateTimeKind.Utc);

        var months2027 = MemberCompletionMonthly.Build([(1L, at)], 2027);
        var months2026 = MemberCompletionMonthly.Build([(1L, at)], 2026);

        Assert.Equal(1, Count(months2027, 1));
        Assert.Equal(0, Count(months2027, 12));
        Assert.All(months2026, m => Assert.Equal(0, m.Count));
    }

    [Fact]
    public void Same_cusdec_completed_on_both_sides_counts_once_at_the_earliest()
    {
        var completions = new[]
        {
            (7L, new DateTime(2026, 3, 5, 0, 0, 0, DateTimeKind.Utc)),  // declarant side
            (7L, new DateTime(2026, 2, 10, 0, 0, 0, DateTimeKind.Utc)), // consignee side (earlier)
        };

        var months = MemberCompletionMonthly.Build(completions, 2026);

        Assert.Equal(1, Count(months, 2));
        Assert.Equal(0, Count(months, 3));
        Assert.Equal(1, months.Sum(m => m.Count));
    }

    [Fact]
    public void Year_bounds_are_colombo_midnight_expressed_as_utc()
    {
        var (from, to) = MemberCompletionMonthly.YearBoundsUtc(2027);

        Assert.Equal(DateTimeKind.Utc, from.Kind);
        Assert.Equal(DateTimeKind.Utc, to.Kind);
        Assert.Equal(new DateTime(2026, 12, 31, 18, 30, 0, DateTimeKind.Utc), from);
        Assert.Equal(new DateTime(2027, 12, 31, 18, 30, 0, DateTimeKind.Utc), to);
    }
}
