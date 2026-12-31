using Cdns.Application.Feature.Dashboard;

namespace Cdns.Application.Tests;

public class MemberCompletionWeeklyTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);

    private static int Count(IReadOnlyList<WeeklyPoint> weekly, DateOnly weekStart) =>
        weekly.Single(w => w.WeekStart == weekStart).Registered;

    [Fact]
    public void Returns_four_windows_oldest_first_matching_the_registered_weekly_windows()
    {
        var weekly = MemberCompletionWeekly.Build([], Today);

        Assert.Equal(4, weekly.Count);
        Assert.Equal(new DateOnly(2026, 5, 19), weekly[0].WeekStart);
        Assert.Equal(new DateOnly(2026, 6, 9), weekly[3].WeekStart);
    }

    [Fact]
    public void Counts_each_cusdec_once_at_its_earliest_completion()
    {
        var weekly = MemberCompletionWeekly.Build(
        [
            (1L, new DateTime(2026, 6, 10, 4, 0, 0, DateTimeKind.Utc)),   // window 4
            (1L, new DateTime(2026, 6, 3, 4, 0, 0, DateTimeKind.Utc)),    // window 3, earlier
        ], Today);

        Assert.Equal(1, weekly.Sum(w => w.Registered));
        Assert.Equal(1, Count(weekly, new DateOnly(2026, 6, 2)));
        Assert.Equal(0, Count(weekly, new DateOnly(2026, 6, 9)));
    }

    [Fact]
    public void Bucket_uses_the_colombo_day_not_the_utc_day()
    {
        // 8 Jun 18:30 UTC is 9 Jun 00:00 in Colombo → the newest window starts 9 Jun.
        var weekly = MemberCompletionWeekly.Build(
            [(1L, new DateTime(2026, 6, 8, 18, 30, 0, DateTimeKind.Utc))], Today);

        Assert.Equal(1, Count(weekly, new DateOnly(2026, 6, 9)));
        Assert.Equal(0, Count(weekly, new DateOnly(2026, 6, 2)));
    }

    [Fact]
    public void Windows_crossing_31_Dec_are_not_limited_by_calendar_year()
    {
        var weekly = MemberCompletionWeekly.Build(
        [
            (1L, new DateTime(2026, 12, 31, 20, 0, 0, DateTimeKind.Utc)), // 1 Jan 01:30 Colombo
            (2L, new DateTime(2026, 12, 28, 4, 0, 0, DateTimeKind.Utc)),  // 28 Dec Colombo
        ], new DateOnly(2027, 1, 5));

        Assert.Equal(new DateOnly(2026, 12, 9), weekly[0].WeekStart);
        Assert.Equal(new DateOnly(2026, 12, 30), weekly[3].WeekStart);
        Assert.Equal(1, Count(weekly, new DateOnly(2026, 12, 30)));
        Assert.Equal(1, Count(weekly, new DateOnly(2026, 12, 23)));
    }

    [Fact]
    public void Empty_input_gives_four_zero_windows()
    {
        var weekly = MemberCompletionWeekly.Build([], Today);

        Assert.Equal(4, weekly.Count);
        Assert.All(weekly, w => Assert.Equal(0, w.Registered));
        Assert.Equal(0, DashboardCalculator.WeeklyAverage(weekly));
    }

    [Fact]
    public void Window_bounds_are_colombo_midnight_expressed_as_utc()
    {
        var (from, to) = MemberCompletionWeekly.WindowBoundsUtc(Today);

        Assert.Equal(DateTimeKind.Utc, from.Kind);
        Assert.Equal(DateTimeKind.Utc, to.Kind);
        // Oldest window starts 19 May 00:00 Colombo; the bound ends 16 Jun 00:00 Colombo.
        Assert.Equal(new DateTime(2026, 5, 18, 18, 30, 0, DateTimeKind.Utc), from);
        Assert.Equal(new DateTime(2026, 6, 15, 18, 30, 0, DateTimeKind.Utc), to);
    }
}
