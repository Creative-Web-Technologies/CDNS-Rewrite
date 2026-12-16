using Cdns.Application.Feature.Subscriptions;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.Company;

namespace Cdns.Application.Feature.Dashboard;

/// <summary>
/// Pure, database-free implementation of the dashboard count rules (ported from
/// legacy). The Infrastructure services resolve EF rows into the input views in
/// <see cref="DashboardModels"/> and delegate here, so the rules can be unit
/// tested in isolation. Nothing in this class touches EF or the clock directly —
/// "today"/"year" are always passed in.
/// </summary>
public static class DashboardCalculator
{
    /// <summary>Default CDNS status that marks a declaration as fully exited.</summary>
    public const string ExitedStatus = "Totally exited";

    /// <summary>CDNS status that marks a declaration as cancelled.</summary>
    public const string CancelledStatus = "Cancelled";

    /// <summary>
    /// The most recent resolved status of a declaration: the event with the
    /// highest sequence number, falling back to the latest timestamp.
    /// </summary>
    public static string? CurrentStatus(CusDecView cusDec)
    {
        var latest = cusDec.Events
            .OrderBy(e => e.Sequence ?? int.MinValue)
            .ThenBy(e => e.At ?? DateTime.MinValue)
            .LastOrDefault();
        return latest?.CdnsStatus;
    }

    /// <summary>
    /// Exited = the newest completion-rule match counts as an exit. Read from the
    /// rule lookup, not from the displayed status label.
    /// </summary>
    public static bool IsExited(CusDecView cusDec) => cusDec.LatestRule is { CountsAsExit: true };

    public static bool IsCancelled(CusDecView cusDec) =>
        string.Equals(CurrentStatus(cusDec), CancelledStatus, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Total / processing / exited / cancelled across the visible declarations.
    /// Exited and cancelled are keyed off the current status; everything else is
    /// processing, so the three buckets always sum to the total.
    /// </summary>
    public static CusDecCounts CountCusDecs(IEnumerable<CusDecView> cusDecs)
    {
        int total = 0, exited = 0, cancelled = 0;
        foreach (var c in cusDecs)
        {
            total++;
            if (IsExited(c)) exited++;
            else if (IsCancelled(c)) cancelled++;
        }
        return new CusDecCounts(total, total - exited - cancelled, exited, cancelled);
    }

    /// <summary>Mean of the weekly window counts, rounded to 2 dp (used by Member and Master cards).</summary>
    public static double WeeklyAverage(IEnumerable<WeeklyPoint> weekly)
    {
        var values = weekly.Select(w => w.Registered).ToList();
        return values.Count == 0 ? 0 : Math.Round(values.Average(), 2);
    }

    /// <summary>
    /// Pending / active / expired subscription counts.
    /// Pending counts requests still awaiting a response; active and expired are
    /// derived from member subscriptions against <paramref name="today"/>.
    /// </summary>
    public static SubscriptionCounts SubscriptionCounts(
        IEnumerable<int> requestStatuses,
        IEnumerable<SubscriptionView> subscriptions,
        DateTimeOffset today)
    {
        var pending = requestStatuses
            .Count(s => s == (int)SubscriptionRequestStatusEnum.Pending);

        var subs = subscriptions as IReadOnlyCollection<SubscriptionView> ?? subscriptions.ToList();

        // Display counts: status + expiry only (no company/HMAC gate, so a history
        // summary never drops rows). Active and expired share one expiry boundary
        // via SubscriptionUsability so they can't drift.
        var active = subs.Count(s =>
            SubscriptionUsability.IsActiveForDisplay(s.StatusEnum, s.ExpiryDate, today));

        var expired = subs.Count(s =>
            SubscriptionUsability.IsExpiredForDisplay(s.StatusEnum, s.ExpiryDate, today));

        return new SubscriptionCounts(pending, active, expired);
    }

}
