namespace Cdns.Application.Feature.Dashboard;

// ── Output DTOs (serialised to the dashboard endpoints) ──────────────────────
// System.Text.Json camel-cases these by default, matching the documented shape.

public sealed record SubscriptionCounts(int Pending, int Active, int Expired);

public sealed record CusDecCounts(int Total, int Processing, int Exited, int Cancelled);

public sealed record MonthlyCompletedPoint(int Month, int Count);

public sealed record WeeklyPoint(DateOnly WeekStart, int Registered);

public sealed record ClearanceSummary(int TotalExited, double? AvgClearanceHours);

/// <summary>
/// The member's "Total clearances" card: average registration→exit time (null when
/// no declaration qualifies), the total of the same times in hours, and how many
/// declarations contributed a time. See <see cref="MemberClearances"/>.
/// </summary>
public sealed record MemberClearanceSummary(double? AvgClearanceHours, double TotalHours, int Declarations);

public sealed record NearestExpiry(
    string CompanyName,
    string SubscriptionType,
    DateTimeOffset StartDate,
    DateTimeOffset ExpiryDate,
    int DaysTotal,
    int DaysUsed,
    int DaysRemaining);

public sealed record DashboardNotification(
    long Id,
    string? Title,
    string? Message,
    DateTimeOffset CreatedAt,
    bool IsSeen);

public sealed record PaymentSummary(
    decimal TotalCif,
    decimal TotalTaxPaid,
    decimal InspectionRecoveries);

/// <summary>
/// Counts for the member's declaration status card, scoped to declarations
/// the member has claimed or completed on the matching subscription side and
/// not yet disclaimed. InProgress covers everything not cancelled or completed.
/// </summary>
public sealed record DeclarationStatusCounts(int InProgress, int Completed, int Cancelled);

/// <summary>
/// Counts for the master's declaration status card. Each CusDec is counted once
/// using the lowest-rank bucket that applies across both sides:
/// Cancelled (rank 0) &gt; InProgress (rank 1) &gt; NotYetClaimed (rank 2) &gt; Completed (rank 3).
/// Disclaimed CusDecs are excluded. Only companies covered by a usable subscription contribute.
/// </summary>
public sealed record MasterDeclarationStatusCounts(
    int Cancelled,
    int InProgress,
    int NotYetClaimed,
    int Completed);

public sealed record MemberDashboardSummary(
    SubscriptionCounts Subscriptions,
    CusDecCounts CusDecs,
    DeclarationStatusCounts DeclarationStatus,
    IReadOnlyList<MonthlyCompletedPoint> MonthlyCompleted,
    IReadOnlyList<WeeklyPoint> Weekly,
    double WeeklyAverage,
    MemberClearanceSummary Clearances,
    NearestExpiry? NearestExpiry,
    IReadOnlyList<DashboardNotification> RecentNotifications);

public sealed record CompanyDashboardSummary(
    SubscriptionCounts Subscriptions,
    CusDecCounts CusDecs,
    MasterDeclarationStatusCounts DeclarationStatus,
    IReadOnlyList<MonthlyCompletedPoint> MonthlyCompleted,
    IReadOnlyList<WeeklyPoint> Weekly,
    double WeeklyAverage,
    ClearanceSummary Clearances,
    IReadOnlyList<DashboardNotification> RecentNotifications,
    PaymentSummary PaymentSummary);

// ── Calculator input views ───────────────────────────────────────────────────
// The Infrastructure services load EF rows into these plain records (resolving
// the ASYCUDA→CDNS status mapping first) and hand them to DashboardCalculator,
// so every count rule is pure and unit-testable without a database.

/// <summary>A single resolved status event on a declaration, in CDNS terms.</summary>
public sealed record StatusEvent(string? CdnsStatus, DateTime? At, int? Sequence);

/// <summary>A declaration visible to the dashboard, with its resolved status history.</summary>
/// <remarks>
/// <see cref="LatestRule"/> is the newest status row matching the completion-rule
/// lookup (both status tables, hidden rows included). Its <c>CountsAsExit</c>
/// decides "exited". Null when no row matches.
/// </remarks>
public sealed record CusDecView(
    DateTime? RegisteredAt,
    IReadOnlyList<StatusEvent> Events,
    Cdns.Application.Feature.Cusdec.CompletionRuleMatch? LatestRule = null);

/// <summary>A member subscription, reduced to the fields the count rules need.</summary>
public sealed record SubscriptionView(int StatusEnum, DateTimeOffset? ExpiryDate);
