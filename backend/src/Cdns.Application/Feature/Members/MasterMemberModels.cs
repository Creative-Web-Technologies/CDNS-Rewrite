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

/// <summary>Names and limits for a member's unfinished CusDecs, as a Master sees and releases them.</summary>
public static class MemberClaims
{
    /// <summary>The most rows listed at once, and the most released by one request.</summary>
    public const int MaxRows = 200;

    public const string Declarant = "Declarant";
    public const string Consignee = "Consignee";
}

/// <summary>One side of a CusDec that the member acknowledged and has not completed.</summary>
/// <param name="Outcome">"Exited", "Cancelled", or null when the CusDec is not finished yet.</param>
public sealed record MemberClaimDto(
    long CusDecId,
    string? CusDecNumber,
    string Side,
    string CompanyName,
    DateTimeOffset? ClaimedAt,
    string? Outcome);

/// <param name="Items">The oldest claims first, at most <see cref="MemberClaims.MaxRows"/>.</param>
/// <param name="TotalCount">All of them, also those not in Items.</param>
public sealed record MemberClaimListDto(IReadOnlyList<MemberClaimDto> Items, int TotalCount);

/// <param name="ClaimedAt">The claim time the Master saw. A newer claim is not released.</param>
public sealed record ReleaseClaimItem(long CusDecId, string? Side, DateTimeOffset? ClaimedAt);

/// <param name="NotReleased">Items left as they were: changed since the list was read, or not the Master's to release.</param>
public sealed record ReleaseClaimsResult(int Released, int NotReleased);
