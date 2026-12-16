using Cdns.Application.Feature.Members;

namespace Cdns.Infrastructure.Tests.Members;

public class MemberFlagCalculatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 4, 30, 0, TimeSpan.Zero);

    // ── R1: repeated failed logins (3 in 15 minutes) ──────────────────────────

    [Fact]
    public void RepeatedFailedLogins_ThreeInExactlyFifteenMinutes_IsFlagged()
    {
        var times = new[] { Now.AddMinutes(-20), Now.AddMinutes(-10), Now.AddMinutes(-5) };
        // 20 -> 5 is exactly 15 minutes: inclusive, so it counts.
        var rule = MemberFlagCalculator.Calculate(Now, times, [], []).RepeatedFailedLogins;

        Assert.True(rule.Flagged);
        Assert.Equal(3, rule.CountLast7Days);
        Assert.Equal(Now.AddMinutes(-5), rule.LastTriggeredAt);
        Assert.Equal(3, rule.Threshold);
        Assert.Equal(15, rule.WindowMinutes);
    }

    [Fact]
    public void RepeatedFailedLogins_TwoInWindow_IsNotFlagged()
    {
        var times = new[] { Now.AddMinutes(-10), Now.AddMinutes(-5) };
        var rule = MemberFlagCalculator.Calculate(Now, times, [], []).RepeatedFailedLogins;

        Assert.False(rule.Flagged);
        Assert.Null(rule.LastTriggeredAt);
        Assert.Equal(2, rule.CountLast7Days);
    }

    [Fact]
    public void RepeatedFailedLogins_ThreeSpreadBeyondFifteenMinutes_IsNotFlagged()
    {
        // First to third is 15 minutes and one second: one second outside the window.
        var times = new[] { Now.AddMinutes(-20), Now.AddMinutes(-10), Now.AddMinutes(-5).AddSeconds(1) };
        var rule = MemberFlagCalculator.Calculate(Now, times, [], []).RepeatedFailedLogins;

        Assert.False(rule.Flagged);
        Assert.Equal(3, rule.CountLast7Days);
    }

    [Fact]
    public void RepeatedFailedLogins_LastTrigger_IsTheLatestQualifyingWindow()
    {
        // Burst at -60m (3 events), then a later burst at -10m (3 events).
        var times = new[]
        {
            Now.AddMinutes(-60), Now.AddMinutes(-59), Now.AddMinutes(-58),
            Now.AddMinutes(-12), Now.AddMinutes(-11), Now.AddMinutes(-10),
        };
        var rule = MemberFlagCalculator.Calculate(Now, times, [], []).RepeatedFailedLogins;

        Assert.True(rule.Flagged);
        Assert.Equal(Now.AddMinutes(-10), rule.LastTriggeredAt);
        Assert.Equal(6, rule.CountLast7Days);
    }

    // ── R2: any lockout in the look-back ──────────────────────────────────────

    [Fact]
    public void Lockout_OneInLookBack_IsFlagged()
    {
        var rule = MemberFlagCalculator.Calculate(Now, [], [Now.AddDays(-1)], []).AccountLockout;

        Assert.True(rule.Flagged);
        Assert.Equal(1, rule.CountLast7Days);
        Assert.Equal(Now.AddDays(-1), rule.LastTriggeredAt);
        Assert.Null(rule.WindowMinutes);
    }

    [Fact]
    public void Lockout_OutsideSevenDays_IsNotFlaggedAndNotCounted()
    {
        var rule = MemberFlagCalculator.Calculate(Now, [], [Now.AddDays(-8)], []).AccountLockout;

        Assert.False(rule.Flagged);
        Assert.Equal(0, rule.CountLast7Days);
        Assert.Null(rule.LastTriggeredAt);
    }

    // ── R5: many disclaims (5 in 60 minutes) ──────────────────────────────────

    [Fact]
    public void ManyDisclaims_FiveInExactlySixtyMinutes_IsFlagged()
    {
        var times = new[]
        {
            Now.AddMinutes(-60), Now.AddMinutes(-45), Now.AddMinutes(-30),
            Now.AddMinutes(-15), Now.AddMinutes(-0),
        };
        var rule = MemberFlagCalculator.Calculate(Now, [], [], times).ManyDisclaims;

        Assert.True(rule.Flagged);
        Assert.Equal(5, rule.CountLast7Days);
        Assert.Equal(Now, rule.LastTriggeredAt);
        Assert.Equal(60, rule.WindowMinutes);
    }

    [Fact]
    public void ManyDisclaims_FourInWindow_IsNotFlagged()
    {
        var times = new[] { Now.AddMinutes(-40), Now.AddMinutes(-30), Now.AddMinutes(-20), Now.AddMinutes(-10) };
        var rule = MemberFlagCalculator.Calculate(Now, [], [], times).ManyDisclaims;

        Assert.False(rule.Flagged);
        Assert.Equal(4, rule.CountLast7Days);
    }

    [Fact]
    public void ManyDisclaims_FiveOverMoreThanAnHour_IsNotFlagged()
    {
        var times = new[]
        {
            Now.AddMinutes(-120), Now.AddMinutes(-90), Now.AddMinutes(-60).AddSeconds(-1),
            Now.AddMinutes(-30), Now.AddMinutes(-1),
        };
        var rule = MemberFlagCalculator.Calculate(Now, [], [], times).ManyDisclaims;

        Assert.False(rule.Flagged);
    }

    [Fact]
    public void AnyFlagged_IsFalse_WhenNothingReachesThreshold()
    {
        var flags = MemberFlagCalculator.Calculate(Now, [Now.AddMinutes(-1)], [], [Now.AddMinutes(-1)]);

        Assert.False(flags.AnyFlagged);
    }
}
