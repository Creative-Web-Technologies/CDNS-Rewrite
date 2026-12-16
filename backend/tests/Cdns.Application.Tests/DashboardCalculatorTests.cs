using Cdns.Application.Feature.Dashboard;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Enums;

namespace Cdns.Application.Tests;

public class DashboardCalculatorTests
{
    private static readonly DateTime Base = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    // The four seeded completion rules, evaluated exactly as the dashboard does.
    private static readonly Cdns.Application.Feature.Cusdec.CompletionRuleSet Rules = new(
    [
        new("700", "", true),
        new("Totally exited", "", true),
        new("900", "", false),
        new("Cancelled", "", false),
    ]);

    private static CusDecView CusDec(DateTime? registered, params (string Cdns, DateTime At, int Seq)[] events) =>
        new(registered,
            events.Select(e => new StatusEvent(e.Cdns, e.At, e.Seq)).ToList(),
            Rules.Evaluate(events.Select(e => ((string?)e.Cdns, (DateTime?)e.At)), null));

    // ── Current status & classification ──────────────────────────────────────

    [Fact]
    public void CurrentStatus_uses_highest_sequence_not_insertion_order()
    {
        var c = CusDec(Base,
            ("Totally exited", Base.AddHours(3), 3),
            ("Registered", Base, 1),
            ("Assessed", Base.AddHours(1), 2));

        Assert.Equal("Totally exited", DashboardCalculator.CurrentStatus(c));
        Assert.True(DashboardCalculator.IsExited(c));
        Assert.False(DashboardCalculator.IsCancelled(c));
    }

    [Fact]
    public void CountCusDecs_buckets_sum_to_total_and_processing_is_remainder()
    {
        var cusDecs = new[]
        {
            CusDec(Base, ("Registered", Base, 1)),                                   // processing
            CusDec(Base, ("Registered", Base, 1), ("Totally exited", Base.AddHours(5), 2)), // exited
            CusDec(Base, ("Cancelled", Base, 1)),                                    // cancelled
            CusDec(Base, ("Assessed", Base, 1)),                                     // processing
        };

        var counts = DashboardCalculator.CountCusDecs(cusDecs);

        Assert.Equal(4, counts.Total);
        Assert.Equal(1, counts.Exited);
        Assert.Equal(1, counts.Cancelled);
        Assert.Equal(2, counts.Processing);
        Assert.Equal(counts.Total, counts.Processing + counts.Exited + counts.Cancelled);
    }

    [Fact]
    public void CurrentStatus_matching_is_case_insensitive()
    {
        var c = CusDec(Base, ("totally EXITED", Base, 1));
        Assert.True(DashboardCalculator.IsExited(c));
    }

    // ── Weekly average ───────────────────────────────────────────────────────

    [Fact]
    public void WeeklyAverage_is_mean_of_window_counts()
    {
        var weekly = new[]
        {
            new WeeklyPoint(new DateOnly(2026, 10, 26), 0),
            new WeeklyPoint(new DateOnly(2026, 11, 2), 0),
            new WeeklyPoint(new DateOnly(2026, 11, 9), 1),
            new WeeklyPoint(new DateOnly(2026, 11, 16), 2),
        };
        Assert.Equal(0.75, DashboardCalculator.WeeklyAverage(weekly));
    }

    // ── Subscription counts ──────────────────────────────────────────────────

    [Fact]
    public void SubscriptionCounts_counts_pending_requests_and_passes_active_expired_through()
    {
        // Active and expired arrive already filtered by the access service (company
        // and key checks). Only Pending is counted here.
        var requests = new[]
        {
            (int)SubscriptionRequestStatusEnum.Pending,
            (int)SubscriptionRequestStatusEnum.Pending,
            (int)SubscriptionRequestStatusEnum.Approved,
            (int)SubscriptionRequestStatusEnum.Rejected,
        };

        var counts = DashboardCalculator.SubscriptionCounts(requests, active: 1, expired: 2);

        Assert.Equal(2, counts.Pending);
        Assert.Equal(1, counts.Active);
        Assert.Equal(2, counts.Expired);
    }
}
