using Cdns.Application.Feature.Subscriptions;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.Company;

namespace Cdns.Application.Feature.Dashboard;

/// <summary>
/// Pure, database-free dashboard rules, so they can be unit tested in isolation. Exited and
/// cancelled are not decided here: the database counts them from cus_dec_completion_rules.
/// </summary>
public static class DashboardCalculator
{
    /// <summary>The exit word the development seed writes.</summary>
    public const string ExitedStatus = "Totally exited";

    /// <summary>The cancellation word the development seed writes.</summary>
    public const string CancelledStatus = "Cancelled";

    /// <summary>Mean of the weekly window counts, rounded to 2 dp (used by Member and Master cards).</summary>
    public static double WeeklyAverage(IEnumerable<WeeklyPoint> weekly)
    {
        var values = weekly.Select(w => w.Registered).ToList();
        return values.Count == 0 ? 0 : Math.Round(values.Average(), 2);
    }

    /// <summary>
    /// Pending / active / expired subscription counts for the dashboard tiles.
    /// Pending counts requests still awaiting a response (unchanged). Active and
    /// expired are the counts of the shared usable and expired rules, already
    /// filtered by the access service (company and HMAC key), so they match the
    /// list behind each tile.
    /// </summary>
    public static SubscriptionCounts SubscriptionCounts(
        IEnumerable<int> requestStatuses,
        int active,
        int expired)
    {
        var pending = requestStatuses
            .Count(s => s == (int)SubscriptionRequestStatusEnum.Pending);

        return new SubscriptionCounts(pending, active, expired);
    }

}
