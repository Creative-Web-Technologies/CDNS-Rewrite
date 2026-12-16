namespace Cdns.Application.Feature.Members;

/// <summary>Status filter for the members list. Predicates are applied in the database.</summary>
public enum MemberStatusFilter
{
    /// <summary>Has an Active subscription under the company.</summary>
    Active,
    /// <summary>No Active subscription and a Pending request.</summary>
    Pending,
    /// <summary>Has subscriptions under the company, none Active, no Pending request.</summary>
    Inactive,
    /// <summary>No subscription under the company, no Pending request, a Rejected request.</summary>
    Rejected,
}

/// <summary>Result of one unusual-activity rule over the look-back.</summary>
/// <param name="Flagged">True when the threshold was reached.</param>
/// <param name="CountLast7Days">Events counted over the look-back (failed logins, lockouts or disclaims).</param>
/// <param name="LastTriggeredAt">When the threshold was last reached; null when never.</param>
/// <param name="Threshold">Count needed to flag.</param>
/// <param name="WindowMinutes">Sliding window length; null when the rule is "any event in the look-back".</param>
public sealed record RuleResultDto(
    bool Flagged,
    int CountLast7Days,
    DateTimeOffset? LastTriggeredAt,
    int Threshold,
    int? WindowMinutes);

public sealed record MemberFlagsDto(
    RuleResultDto RepeatedFailedLogins,
    RuleResultDto AccountLockout,
    RuleResultDto ManyDisclaims)
{
    public bool AnyFlagged =>
        RepeatedFailedLogins.Flagged || AccountLockout.Flagged || ManyDisclaims.Flagged;
}

public sealed record MasterMemberListItemDto(
    long MemberId,
    string Name,
    string Email,
    string StatusLabel,
    bool ActivityVisible,
    DateTimeOffset? LastLoginDateTime,
    int? LoginCount,
    MemberFlagsDto? Flags);

public sealed record MasterMemberDetailDto(
    long MemberId,
    string Name,
    string Email,
    string StatusLabel,
    int SubscriptionCount,
    int RequestCount,
    bool ActivityVisible,
    string? ActivityHiddenReason,
    DateTimeOffset? LastLoginDateTime,
    int? LoginCount,
    MemberFlagsDto? Flags);

public sealed record MemberSubscriptionRowDto(
    long MemberSubscriptionId,
    string? SubscriptionNumber,
    string SubscriptionName,
    string SubscriptionType,
    DateTimeOffset StartDate,
    DateTimeOffset? ExpiryDate,
    string StatusLabel,
    bool IsActive);

/// <summary>A login. No IP address is returned; the device is a browser and OS label.</summary>
public sealed record MemberLoginDto(long MemberUserLoginDetailId, DateTimeOffset LoginDateTime, string Device);

/// <param name="Key">Stable id: source rank and source row id. Unique within a feed.</param>
/// <param name="Category">"Account", "CusDec" or "Subscription".</param>
/// <param name="Actor">"Member", a Master's name, "Administrator" or "System".</param>
public sealed record MemberActivityItemDto(
    string Key,
    string Category,
    string Action,
    DateTimeOffset OccurredAt,
    string Actor,
    string? Detail);
