using System.Linq.Expressions;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.CompanySubscriptionManagement;

namespace Cdns.Application.Feature.Subscriptions;

/// <summary>
/// Single definition of what makes a member subscription "usable" (B01), so the
/// access sites can't drift apart. "Usable" = status Activate, not past expiry
/// (Colombo business day), and the owning company Active and not soft-deleted.
///
/// "Expired" (dashboard tile and Master list filter) = status Expired, or status
/// Activate with an end date before today, AND the same owning-company check.
///
/// HMAC verification (B02) is intentionally NOT part of these predicates: it
/// cannot be expressed in SQL and must run in memory after materialisation (see
/// ISubscriptionAccessService). These predicates are the SQL-translatable gate;
/// the access service applies them and then verifies the key.
///
/// The display helpers (<see cref="IsActiveForDisplay"/> /
/// <see cref="IsExpiredForDisplay"/>) are the status+expiry-only rules used by
/// badges and member lookups; they deliberately omit the company/HMAC gate.
/// </summary>
public static class SubscriptionUsability
{
    // ── Shared building blocks (each defined once) ────────────────────────────

    /// <summary>The company is Active and not soft-deleted. For queries on companies.</summary>
    public static Expression<Func<Company, bool>> ActiveCompany { get; } =
        c => c.CompanyStatusEnum == (int)CompanyStatusEnum.Active && !c.IsDeleted;

    /// <summary>The owning company passes <see cref="ActiveCompany"/>.</summary>
    private static Expression<Func<MemberSubscription, bool>> CompanyUsable()
    {
        Expression<Func<MemberSubscription, Company?>> owner = s => s.Company;
        var active = new ParameterReplacer(ActiveCompany.Parameters[0], owner.Body).Visit(ActiveCompany.Body)!;
        var exists = Expression.NotEqual(owner.Body, Expression.Constant(null, typeof(Company)));
        return Expression.Lambda<Func<MemberSubscription, bool>>(
            Expression.AndAlso(exists, active), owner.Parameters);
    }

    private sealed class ParameterReplacer(ParameterExpression from, Expression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }

    /// <summary>Status Activate and the end date is today or later.</summary>
    private static Expression<Func<MemberSubscription, bool>> ActiveStatusAndCurrentEnd(DateTimeOffset today) =>
        s => s.MemberSubscriptionStatusEnum == (int)MemberSubscriptionStatusEnum.Activate
             && s.ExpiryDate != null && s.ExpiryDate >= today;

    /// <summary>Status Expired (any end date), or status Activate with an end date before today.</summary>
    private static Expression<Func<MemberSubscription, bool>> ExpiredStatusOrPastEnd(DateTimeOffset today) =>
        s => s.MemberSubscriptionStatusEnum == (int)MemberSubscriptionStatusEnum.Expired
             || (s.MemberSubscriptionStatusEnum == (int)MemberSubscriptionStatusEnum.Activate
                 && s.ExpiryDate != null && s.ExpiryDate < today);

    /// <summary>Combines two single-parameter predicates with AND into one expression tree.</summary>
    private static Expression<Func<MemberSubscription, bool>> And(
        Expression<Func<MemberSubscription, bool>> left,
        Expression<Func<MemberSubscription, bool>> right)
    {
        var parameter = Expression.Parameter(typeof(MemberSubscription), "s");
        var body = Expression.AndAlso(
            new ParameterRebinder(parameter).Visit(left.Body)!,
            new ParameterRebinder(parameter).Visit(right.Body)!);
        return Expression.Lambda<Func<MemberSubscription, bool>>(body, parameter);
    }

    private sealed class ParameterRebinder(ParameterExpression target) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) =>
            node.Type == typeof(MemberSubscription) ? target : base.VisitParameter(node);
    }

    // ── Full "usable" rule (status + expiry + company) ────────────────────────

    /// <summary>
    /// EF-translatable usable predicate WITHOUT the owner check. Callers that
    /// scope by company or master pre-filter the query and apply this.
    /// </summary>
    public static Expression<Func<MemberSubscription, bool>> UsableExpression(DateTimeOffset today) =>
        And(ActiveStatusAndCurrentEnd(today), CompanyUsable());

    /// <summary>
    /// EF-translatable usable predicate WITH the owner check, for the member's own
    /// subscriptions (member switcher list, member dashboard).
    /// </summary>
    public static Expression<Func<MemberSubscription, bool>> UsableExpression(long ownerMemberId, DateTimeOffset today) =>
        And(s => s.MemberId == ownerMemberId, UsableExpression(today));

    /// <summary>
    /// EF-translatable expired predicate: expired status or past end date (Activate
    /// only), with the same company gate as <see cref="UsableExpression(DateTimeOffset)"/>.
    /// </summary>
    public static Expression<Func<MemberSubscription, bool>> ExpiredExpression(DateTimeOffset today) =>
        And(ExpiredStatusOrPastEnd(today), CompanyUsable());

    /// <summary>
    /// In-memory counterpart of <see cref="UsableExpression(DateTimeOffset)"/>,
    /// kept equivalent so the two can't diverge.
    /// </summary>
    public static bool IsUsable(MemberSubscription s, DateTimeOffset today) =>
        s.MemberSubscriptionStatusEnum == (int)MemberSubscriptionStatusEnum.Activate
        && s.ExpiryDate != null && s.ExpiryDate >= today
        && s.Company != null
        && s.Company.CompanyStatusEnum == (int)CompanyStatusEnum.Active
        && !s.Company.IsDeleted;

    /// <summary>
    /// In-memory counterpart of <see cref="ExpiredExpression"/>.
    /// </summary>
    public static bool IsExpired(MemberSubscription s, DateTimeOffset today) =>
        (s.MemberSubscriptionStatusEnum == (int)MemberSubscriptionStatusEnum.Expired
         || (s.MemberSubscriptionStatusEnum == (int)MemberSubscriptionStatusEnum.Activate
             && s.ExpiryDate != null && s.ExpiryDate < today))
        && s.Company != null
        && s.Company.CompanyStatusEnum == (int)CompanyStatusEnum.Active
        && !s.Company.IsDeleted;

    // ── Display-only rules (status + expiry, no company/HMAC) ─────────────────

    /// <summary>The shared expiry boundary: has an expiry and it is today or later.</summary>
    public static bool ExpiryIsCurrent(DateTimeOffset? expiryDate, DateTimeOffset today) =>
        expiryDate is not null && expiryDate >= today;

    /// <summary>Active for a badge: Activate status and not past expiry.</summary>
    public static bool IsActiveForDisplay(int statusEnum, DateTimeOffset? expiryDate, DateTimeOffset today) =>
        statusEnum == (int)MemberSubscriptionStatusEnum.Activate
        && ExpiryIsCurrent(expiryDate, today);

    /// <summary>
    /// Expired for a badge: Expired status, or it has an expiry that is in the past.
    /// Defined as the inverse of the shared expiry boundary.
    /// </summary>
    public static bool IsExpiredForDisplay(int statusEnum, DateTimeOffset? expiryDate, DateTimeOffset today) =>
        statusEnum == (int)MemberSubscriptionStatusEnum.Expired
        || (expiryDate is not null && !ExpiryIsCurrent(expiryDate, today));
}
