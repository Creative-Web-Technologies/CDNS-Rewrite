namespace Cdns.Application.Feature.Notifications;

// ── Output DTOs (serialised to the notifications endpoints) ──────────────────
// System.Text.Json camel-cases these by default, matching the documented shape.

/// <summary>A single notification row for the member's notifications list.</summary>
public sealed record NotificationListItem(
    long Id,
    string? Title,
    string? Message,
    DateTimeOffset NotificationDateTime,
    bool IsSeen,
    DateTimeOffset? SeenDateTime,
    int NotificationType);

/// <summary>A page of notifications plus the member's totals.</summary>
public sealed record NotificationListResult(
    IReadOnlyList<NotificationListItem> Items,
    int TotalCount,
    int UnreadCount);
