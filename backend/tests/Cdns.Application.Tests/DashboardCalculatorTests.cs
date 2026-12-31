using Cdns.Application.Feature.Dashboard;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Enums;

namespace Cdns.Application.Tests;

public class DashboardCalculatorTests
{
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
