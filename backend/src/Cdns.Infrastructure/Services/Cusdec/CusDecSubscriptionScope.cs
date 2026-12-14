using Cdns.Application.Feature.Cusdec;
using Cdns.Application.Feature.Subscriptions;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Services.Cusdec;

/// <summary>
/// Shared subscription resolution and company-side data scoping used by both
/// <see cref="CusDecService"/> and <see cref="ContainerService"/>. Encapsulates
/// the ownership check (OwnedSubscriptions) and the full gate (ISubscriptionAccessService).
/// </summary>
public sealed class CusDecSubscriptionScope
{
    private readonly CdnsDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly ISubscriptionAccessService _access;

    public CusDecSubscriptionScope(
        CdnsDbContext db, ICurrentUser currentUser, ISubscriptionAccessService access)
    {
        _db = db;
        _currentUser = currentUser;
        _access = access;
    }

    public IQueryable<MemberSubscription> OwnedSubscriptions() =>
        _db.MemberSubscriptions.Where(s => s.MemberId == _currentUser.MemberId);

    /// <summary>Returns owned subscriptions that pass usability and HMAC checks.</summary>
    public Task<List<MemberSubscription>> GetUsableOwnedSubscriptionsAsync(
        DateTimeOffset today, CancellationToken ct) =>
        _access.GetUsableAsync(OwnedSubscriptions(), today, ct);

    /// <summary>
    /// Resolves one subscription: checks ownership (NotFound if not owned), then
    /// runs the full access gate. Returns Ok with the loaded subscription on success.
    /// </summary>
    public async Task<CusDecAccess<MemberSubscription>> ResolveAsync(
        long memberSubscriptionId, CancellationToken ct)
    {
        var ownerMemberId = await OwnedSubscriptions()
            .Where(s => s.MemberSubscriptionId == memberSubscriptionId)
            .Select(s => (long?)s.MemberId)
            .FirstOrDefaultAsync(ct);

        if (ownerMemberId is null)
            return CusDecAccess<MemberSubscription>.Fail(SubscriptionAccessCode.NotFound);

        var check = await _access.CheckAsync(memberSubscriptionId, ownerMemberId.Value, ct);
        return check.IsOk
            ? CusDecAccess<MemberSubscription>.Ok(check.Subscription!)
            : CusDecAccess<MemberSubscription>.Fail(check.Code);
    }

    /// <summary>
    /// True when the signed-in caller is a Member (not the company Master). Read from the
    /// session's MemberType claim, never from the request. Members see only unclaimed
    /// declarations and their own; the Master sees the whole company side.
    /// </summary>
    private bool IsMemberView => _currentUser.MemberType == MemberType.Member;

    /// <summary>
    /// Company match on the subscription's side (Declarant or Consignee), with no
    /// member filtering. Internal building block for the scopes below.
    /// </summary>
    private IQueryable<CusDec> SideScopedCusDecs(MemberSubscription sub) =>
        IsDeclarant(sub)
            ? _db.CusDecs.Where(c => c.DeclarantCompanyId == sub.CompanyId)
            : _db.CusDecs.Where(c => c.ConsigneeCompanyId == sub.CompanyId);

    /// <summary>
    /// Member rule on the subscription's side. Allowed: claimed by me, or unclaimed and
    /// either not disclaimed or disclaimed by me. Hidden: claimed by a colleague, and
    /// disclaimed by a colleague. A Master is never filtered here.
    /// </summary>
    private IQueryable<CusDec> ApplyMemberVisibility(IQueryable<CusDec> q, MemberSubscription sub)
    {
        if (!IsMemberView) return q;

        var me = _currentUser.MemberId;
        return IsDeclarant(sub)
            ? q.Where(c => c.DeclarantClaimedById == me
                || (c.DeclarantClaimedById == null
                    && (c.DeclarantDisclaimedById == null || c.DeclarantDisclaimedById == me)))
            : q.Where(c => c.ConsigneeClaimedById == me
                || (c.ConsigneeClaimedById == null
                    && (c.ConsigneeDisclaimedById == null || c.ConsigneeDisclaimedById == me)));
    }

    /// <summary>
    /// Scopes the CusDec table to declarations visible on the subscription's side. Used by
    /// the read endpoints (list, strip and counts, detail, timeline, offices). For a Member,
    /// a colleague's claim and a colleague's disclaim are both excluded (404 on detail).
    /// Does NOT apply tab filtering.
    /// </summary>
    public IQueryable<CusDec> CusDecsScopedTo(MemberSubscription sub) =>
        ApplyMemberVisibility(SideScopedCusDecs(sub), sub);

    /// <summary>
    /// Scopes the CusDec table for the action endpoints (acknowledge, disclaim, complete,
    /// reopen) and for the single-item response they return. For a Member, a colleague's
    /// claim is still found here, so acknowledge keeps its current response. A colleague's
    /// disclaim is hidden (not found). A Master is unfiltered.
    /// </summary>
    public IQueryable<CusDec> CusDecsForActionScopedTo(MemberSubscription sub)
    {
        var q = SideScopedCusDecs(sub);
        if (!IsMemberView) return q;

        var me = _currentUser.MemberId;
        return IsDeclarant(sub)
            ? q.Where(c => c.DeclarantDisclaimedById == null || c.DeclarantDisclaimedById == me)
            : q.Where(c => c.ConsigneeDisclaimedById == null || c.ConsigneeDisclaimedById == me);
    }

    /// <summary>
    /// Scopes the CusDec table to declarations that are visible in the Container page:
    /// company match on the subscription's side AND claimed AND not disclaimed, and for a
    /// Member, claimed by me. Completed CusDecs (claimed + not disclaimed + completedDateTime != null) are included.
    /// </summary>
    public IQueryable<CusDec> ContainerVisibleCusDecsScopedTo(MemberSubscription sub)
    {
        var claimedAndOpen = IsDeclarant(sub)
            ? _db.CusDecs.Where(c =>
                c.DeclarantCompanyId == sub.CompanyId &&
                c.DeclarantClaimedById != null &&
                c.DeclarantDisclaimedById == null)
            : _db.CusDecs.Where(c =>
                c.ConsigneeCompanyId == sub.CompanyId &&
                c.ConsigneeClaimedById != null &&
                c.ConsigneeDisclaimedById == null);

        return ApplyMemberVisibility(claimedAndOpen, sub);
    }

    /// <summary>
    /// Scopes the CusDecContainer table to containers associated with CusDeclarations
    /// visible in the Container page (claimed, not disclaimed, correct company side).
    /// For a Member, the CusDec must be claimed by me. The CusDec navigation property is
    /// included so callers can project CusDec fields.
    /// </summary>
    public IQueryable<CusDecContainer> ContainersScopedTo(MemberSubscription sub)
    {
        var companyId = sub.CompanyId;
        var isMember = IsMemberView;
        var me = isMember ? _currentUser.MemberId : 0L;

        return IsDeclarant(sub)
            ? _db.CusDecContainers
                .Include(c => c.CusDec)
                .Where(c =>
                    c.CusDec != null &&
                    c.CusDec.DeclarantCompanyId == companyId &&
                    c.CusDec.DeclarantClaimedById != null &&
                    c.CusDec.DeclarantDisclaimedById == null &&
                    (!isMember || c.CusDec.DeclarantClaimedById == me))
            : _db.CusDecContainers
                .Include(c => c.CusDec)
                .Where(c =>
                    c.CusDec != null &&
                    c.CusDec.ConsigneeCompanyId == companyId &&
                    c.CusDec.ConsigneeClaimedById != null &&
                    c.CusDec.ConsigneeDisclaimedById == null &&
                    (!isMember || c.CusDec.ConsigneeClaimedById == me));
    }

    public static bool IsDeclarant(MemberSubscription sub) =>
        sub.SubscriptionTypeEnum == (int)SubscriptionTypeEnum.Declarant;
}
