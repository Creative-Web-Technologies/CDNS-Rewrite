using Cdns.Application.Feature.Members;
using Cdns.Application.Feature.Subscriptions;

namespace Cdns.Application.Interfaces;

/// <summary>
/// Master view of the members connected to the Master's companies. Scope is by company id. It only
/// reads, except for releasing a member's unfinished CusDecs.
/// Methods that take a member id return null when that member is not connected to the Master's
/// companies (or is a Master or deleted), and the caller maps null to 404.
/// </summary>
public interface IMasterMemberService
{
    Task<PagedResult<MasterMemberListItemDto>> GetMembersAsync(
        string? search, MemberStatusFilter? status, int page, int pageSize, CancellationToken ct = default);

    Task<MasterMemberDetailDto?> GetMemberAsync(long memberId, CancellationToken ct = default);

    Task<PagedResult<MemberSubscriptionRowDto>?> GetSubscriptionsAsync(
        long memberId, int page, int pageSize, CancellationToken ct = default);

    /// <summary>Null when the member has no subscription under the Master's companies (activity is hidden).</summary>
    Task<PagedResult<MemberLoginDto>?> GetLoginsAsync(
        long memberId, int page, int pageSize, CancellationToken ct = default);

    /// <summary>Null when the member has no subscription under the Master's companies (activity is hidden).</summary>
    Task<PagedResult<MemberActivityItemDto>?> GetActivityAsync(
        long memberId, int page, int pageSize, CancellationToken ct = default);

    /// <summary>
    /// The member's unfinished CusDecs on the sides of the Master's companies. Null when the member
    /// has no subscription under those companies; an ended subscription is enough.
    /// </summary>
    Task<MemberClaimListDto?> GetClaimsAsync(long memberId, CancellationToken ct = default);

    /// <summary>
    /// Puts the given unfinished CusDecs back to New and tells the member. Null as in
    /// <see cref="GetClaimsAsync"/>.
    /// </summary>
    Task<ReleaseClaimsResult?> ReleaseClaimsAsync(
        long memberId, IReadOnlyList<ReleaseClaimItem> items, CancellationToken ct = default);
}
