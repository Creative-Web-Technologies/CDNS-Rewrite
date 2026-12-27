using Cdns.Application.Feature.Dashboard;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Cusdec;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Services.Dashboard;

/// <summary>
/// Shared data-loading for both dashboard services: the counts of the declarations
/// visible under a set of active subscriptions (TIN first-9 match, keyed to the
/// subscription side), and the member's notifications.
/// </summary>
internal static class DashboardSupport
{
    /// <summary>First nine characters of a TIN — the legacy match key.</summary>
    internal static string? Key(string? tin) =>
        string.IsNullOrEmpty(tin) ? null : tin.Length <= 9 ? tin : tin[..9];

    /// <summary>
    /// A subscription's visibility scope: the matched company TIN key and which
    /// side (declarant vs consignee) of a declaration it unlocks.
    /// </summary>
    internal readonly record struct Scope(string TinKey, SubscriptionType Side);

    /// <summary>
    /// Counts the declarations visible under <paramref name="scopes"/> by outcome, in the
    /// database. A declaration is visible when its declarant TIN (for declarant
    /// subscriptions) or consignee TIN (for consignee subscriptions) matches a scope on the
    /// first 9 chars.
    /// </summary>
    internal static async Task<CusDecCounts> CountVisibleCusDecsAsync(
        CdnsDbContext db, CusDecFinishingRules rules, IReadOnlyCollection<Scope> scopes, CancellationToken ct)
    {
        var declKeys = scopes.Where(s => s.Side == SubscriptionType.Declarant)
            .Select(s => s.TinKey).Distinct().ToList();
        var consKeys = scopes.Where(s => s.Side == SubscriptionType.Consignee)
            .Select(s => s.TinKey).Distinct().ToList();

        if (declKeys.Count == 0 && consKeys.Count == 0)
            return new CusDecCounts(0, 0, 0, 0);

        var counts = await CountsQuery(db, rules, declKeys, consKeys).ToListAsync(ct);
        int Of(bool? countsAsExit) => counts.SingleOrDefault(c => c.CountsAsExit == countsAsExit)?.Count ?? 0;
        return new CusDecCounts(
            Total: counts.Sum(c => c.Count), Processing: Of(null), Exited: Of(true), Cancelled: Of(false));
    }

    internal sealed record OutcomeCount(bool? CountsAsExit, int Count);

    /// <summary>At most three rows: exited, cancelled and neither.</summary>
    internal static IQueryable<OutcomeCount> CountsQuery(
        CdnsDbContext db, CusDecFinishingRules rules, IReadOnlyList<string> declKeys, IReadOnlyList<string> consKeys)
    {
        // Substring(0,9) maps to SQL substring(... from 1 for 9); null-safe in SQL.
        var visible = db.CusDecs.Where(c =>
            (c.DeclarantTinNumber != null && declKeys.Contains(c.DeclarantTinNumber.Substring(0, 9))) ||
            (c.ConsigneeTinNumber != null && consKeys.Contains(c.ConsigneeTinNumber.Substring(0, 9))));

        return CusDecOutcomes.For(db, rules, visible)
            .GroupBy(x => x.CountsAsExit)
            .Select(g => new OutcomeCount(g.Key, g.Count()));
    }

    /// <summary>Top-5 most recent, non-deleted notifications for a member.</summary>
    internal static async Task<List<DashboardNotification>> LoadRecentNotificationsAsync(
        CdnsDbContext db, long memberId, CancellationToken ct) =>
        await db.MemberNotifications
            .Where(n => n.MemberId == memberId && !n.IsDeleted)
            .OrderByDescending(n => n.NotificationDateTime)
            .Take(5)
            .Select(n => new DashboardNotification(
                n.MemberNotificationId, n.Title, n.Message, n.NotificationDateTime, n.IsSeen))
            .ToListAsync(ct);

    internal static Task<int> UnreadNotificationCountAsync(
        CdnsDbContext db, long memberId, CancellationToken ct) =>
        db.MemberNotifications.CountAsync(
            n => n.MemberId == memberId && !n.IsDeleted && !n.IsSeen, ct);
}
