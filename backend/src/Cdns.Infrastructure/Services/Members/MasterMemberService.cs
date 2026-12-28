using System.Linq.Expressions;
using Cdns.Application.Feature.Members;
using Cdns.Application.Feature.Subscriptions;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Cusdec;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Services.Members;

/// <summary>
/// Master view of the members connected to the Master's companies. Every query is scoped by
/// company id (never TIN). Activity and logins are shown only for members with a subscription
/// under those companies. Plain EF Core LINQ; paging happens in the database.
/// </summary>
public sealed class MasterMemberService(
    CdnsDbContext db,
    ICurrentUser currentUser,
    IBusinessClock clock) : IMasterMemberService
{
    private const int DefaultLoginPageSize = 10;
    private const int MaxPageSize = 100;
    private const int MaxPage = 10_000;
    private static readonly int[] LoginPageSizes = [10, 25, 50];

    private const string LoginFailed = nameof(MemberActivityEvent.LoginFailed);
    private const string AccountLocked = nameof(MemberActivityEvent.AccountLocked);
    // An automatic completion belongs to one company, so it is not an account event: listing it here
    // would show it to the Masters of the member's other companies. GetActivityAsync shows it on the
    // CusDec's own row instead, which is limited to the Master's companies.
    private static readonly string[] AccountEvents = Enum.GetNames<MemberActivityEvent>()
        .Where(e => e != nameof(MemberActivityEvent.CusDecAutoCompleted)).ToArray();

    // ── Members list and detail ───────────────────────────────────────────────

    public async Task<PagedResult<MasterMemberListItemDto>> GetMembersAsync(
        string? search, MemberStatusFilter? status, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Clamp(page, 1, MaxPage);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        var companyIds = await MasterCompanyIdsAsync(ct);
        var today = clock.StartOfToday();

        var query = MembersInScope(companyIds);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var lower = search.Trim().ToLower();
            query = query.Where(m =>
                (m.FirstName != null && m.FirstName.ToLower().Contains(lower)) ||
                (m.LastName != null && m.LastName.ToLower().Contains(lower)) ||
                (m.Email != null && m.Email.ToLower().Contains(lower)));
        }

        query = ApplyStatus(query, companyIds, today, status);

        var total = await query.CountAsync(ct);

        var members = await query
            .OrderBy(m => m.FirstName)
            .ThenBy(m => m.LastName)
            .ThenBy(m => m.MemberId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(m => new MemberRow(m.MemberId, m.FirstName, m.LastName, m.Email))
            .ToListAsync(ct);

        var summaries = await BuildSummariesAsync(
            members.Select(m => m.MemberId).ToList(), companyIds, today, clock.Now(), ct);

        var items = members.Select(m =>
        {
            var s = summaries[m.MemberId];
            return new MasterMemberListItemDto(
                m.MemberId, DisplayName(m), m.Email ?? "—", s.StatusLabel,
                s.ActivityVisible, s.LastLogin, s.LoginCount, s.Flags);
        }).ToList();

        return new PagedResult<MasterMemberListItemDto>(items, total, page, pageSize);
    }

    public async Task<MasterMemberDetailDto?> GetMemberAsync(long memberId, CancellationToken ct = default)
    {
        var companyIds = await MasterCompanyIdsAsync(ct);

        var member = await MembersInScope(companyIds)
            .Where(m => m.MemberId == memberId)
            .Select(m => new MemberRow(m.MemberId, m.FirstName, m.LastName, m.Email))
            .FirstOrDefaultAsync(ct);

        if (member is null) return null;

        var s = (await BuildSummariesAsync(
            [memberId], companyIds, clock.StartOfToday(), clock.Now(), ct))[memberId];

        return new MasterMemberDetailDto(
            member.MemberId, DisplayName(member), member.Email ?? "—", s.StatusLabel,
            s.SubscriptionCount, s.RequestCount, s.ActivityVisible,
            s.ActivityVisible ? null : "Activity is shown only for members with a subscription under your companies.",
            s.LastLogin, s.LoginCount, s.Flags);
    }

    // ── Subscriptions (company scope only) ────────────────────────────────────

    public async Task<PagedResult<MemberSubscriptionRowDto>?> GetSubscriptionsAsync(
        long memberId, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Clamp(page, 1, MaxPage);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        var companyIds = await MasterCompanyIdsAsync(ct);
        if (!await MemberInScopeAsync(memberId, companyIds, ct)) return null;

        var today = clock.StartOfToday();

        var query = db.MemberSubscriptions
            .Where(s => s.MemberId == memberId && companyIds.Contains(s.CompanyId));

        var total = await query.CountAsync(ct);

        var rows = await query
            .OrderByDescending(s => s.StartDate)
            .ThenByDescending(s => s.MemberSubscriptionId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(s => new SubscriptionRow(
                s.MemberSubscriptionId, s.MemberSubscriptionNumber, s.SubscriptionName,
                s.SubscriptionTypeEnum, s.StartDate, s.ExpiryDate, s.MemberSubscriptionStatusEnum))
            .ToListAsync(ct);

        var items = rows.Select(r => new MemberSubscriptionRowDto(
            r.Id, r.Number, r.Name,
            r.TypeEnum == (int)SubscriptionTypeEnum.Declarant ? "Declarant" : "Consignee",
            r.StartDate, r.ExpiryDate,
            SubscriptionLabel(r.StatusEnum, r.ExpiryDate, today),
            SubscriptionUsability.IsActiveForDisplay(r.StatusEnum, r.ExpiryDate, today))).ToList();

        return new PagedResult<MemberSubscriptionRowDto>(items, total, page, pageSize);
    }

    // ── Logins (activity-visible members only) ────────────────────────────────

    public async Task<PagedResult<MemberLoginDto>?> GetLoginsAsync(
        long memberId, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Clamp(page, 1, MaxPage);
        pageSize = LoginPageSizes.Contains(pageSize) ? pageSize : DefaultLoginPageSize;

        var companyIds = await MasterCompanyIdsAsync(ct);
        if (!await ActivityVisibleAsync(memberId, companyIds, ct)) return null;

        var query = db.MemberUserLoginDetails.Where(l => l.MemberId == memberId);

        var total = await query.CountAsync(ct);

        var rows = await query
            .OrderByDescending(l => l.LoginDateTime)
            .ThenByDescending(l => l.MemberUserLoginDetailId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(l => new LoginRow(l.MemberUserLoginDetailId, l.LoginDateTime, l.UserAgent))
            .ToListAsync(ct);

        // IpAddress is deliberately not selected: Masters do not see IPs (decision G-2).
        var items = rows.Select(r => new MemberLoginDto(
            r.Id, r.LoginDateTime, MemberDeviceLabel.From(r.UserAgent))).ToList();

        return new PagedResult<MemberLoginDto>(items, total, page, pageSize);
    }

    // ── Activity feed (merged, newest first) ──────────────────────────────────

    public async Task<PagedResult<MemberActivityItemDto>?> GetActivityAsync(
        long memberId, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Clamp(page, 1, MaxPage);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        var companyIds = await MasterCompanyIdsAsync(ct);
        if (!await ActivityVisibleAsync(memberId, companyIds, ct)) return null;

        // Each source is counted in full and only its newest (page * pageSize) rows are read.
        // Every source orders by (time desc, id asc), and the merge adds (rank asc, id asc), so the
        // order is total: no row repeats or goes missing between pages, even when times tie.
        var take = page * pageSize;
        var rows = new List<ActivityRow>();
        var total = 0;

        // Rank 1: account events (member_activity_logs). The member is always the actor.
        var accountPage = await NewestAsync(AccountSource(db, memberId), take, ct);
        total += accountPage.Total;
        rows.AddRange(accountPage.Items.Select(r => new ActivityRow(
            r.At, RankAccount, r.Id, "Account", AccountLabel(r.Activity), memberId, "Member", null)));

        // Ranks 2-7: CusDec acknowledge, disclaim and complete, per side, for this company's CusDecs only.
        foreach (var (rank, side, action, source) in CusDecSources(db, memberId, companyIds))
        {
            var part = await NewestAsync(source, take, ct);
            total += part.Total;
            rows.AddRange(part.Items.Select(r => new ActivityRow(
                ToUtc(r.At), rank, r.Id, "CusDec", action, memberId, "Member", CusDecDetail(side, r))));
        }

        // Rank 8: requests this member made to these companies. Cancelled requests are not
        // included: the table keeps only the status, with no actor or time.
        var requestedPage = await NewestAsync(RequestedSource(db, memberId, companyIds), take, ct);
        total += requestedPage.Total;
        rows.AddRange(requestedPage.Items.Select(r => new ActivityRow(
            r.At, RankRequested, r.Id, "Subscription", "Requested", memberId, "Member", r.Number)));

        // Rank 9: approvals and rejections. The responder and time are on the request row.
        var respondedPage = await NewestAsync(RespondedSource(db, memberId, companyIds), take, ct);
        total += respondedPage.Total;
        rows.AddRange(respondedPage.Items.Select(r => new ActivityRow(
            r.At, RankResponded, r.Id, "Subscription",
            r.Status == (int)SubscriptionRequestStatusEnum.Approved ? "Approved" : "Rejected",
            r.ResponderId, "Master", r.Number)));

        // Rank 10: deactivations by the Master (or an administrator), from the status history.
        var deactivatedPage = await NewestAsync(DeactivatedSource(db, memberId, companyIds), take, ct);
        total += deactivatedPage.Total;
        rows.AddRange(deactivatedPage.Items.Select(r => new ActivityRow(
            r.At, RankDeactivated, r.Id, "Subscription", "Deactivated", r.MasterMemberId,
            r.MasterMemberId is not null ? "Master"
                : r.EmployeeId is not null ? "Administrator"
                : "System",
            r.Comment)));

        var pageRows = rows
            .OrderByDescending(r => r.At)
            .ThenBy(r => r.Rank)
            .ThenBy(r => r.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        var automatic = await AutomaticCompletionsAsync(memberId, pageRows, ct);
        var names = await ActorNamesAsync(
            pageRows.Where(r => r.ActorId is not null && r.ActorId != memberId)
                    .Select(r => r.ActorId!.Value).Distinct().ToList(), ct);

        var items = pageRows.Select(r => new MemberActivityItemDto(
            $"{r.Rank}:{r.Id}",
            r.Category, automatic.Contains((r.Rank, r.Id)) ? "Completed automatically" : r.Action, r.At,
            r.ActorId == memberId ? "Member"
                : r.ActorId is not null && names.TryGetValue(r.ActorId.Value, out var n) ? n
                : r.ActorId is not null ? "Master"
                : r.ActorFallback,
            r.Detail)).ToList();

        return new PagedResult<MemberActivityItemDto>(items, total, page, pageSize);
    }

    /// <summary>
    /// Which of these completions were automatic. The history row must be for the same CusDec, side
    /// and time as the completion, so one that was reopened and completed by hand is not matched.
    /// </summary>
    private async Task<HashSet<(int Rank, long CusDecId)>> AutomaticCompletionsAsync(
        long memberId, List<ActivityRow> rows, CancellationToken ct)
    {
        var completions = rows.Where(r => r.Rank is RankDeclarantCompleted or RankConsigneeCompleted).ToList();
        if (completions.Count == 0) return [];

        var times = completions.Select(r => r.At).Distinct().ToList();
        var history = (await db.MemberActivityLogs
                .Where(a => a.MemberId == memberId
                            && a.Activity == nameof(MemberActivityEvent.CusDecAutoCompleted)
                            && a.LogDateTime != null && times.Contains(a.LogDateTime.Value))
                .Select(a => new { At = a.LogDateTime!.Value, a.ActivityJson })
                .ToListAsync(ct))
            .Select(a => (a.At, a.ActivityJson)).ToHashSet();

        return completions
            .Where(r => history.Contains((r.At, CusDecAutoCompleteService.HistoryDetails(
                r.Id, r.Rank == RankDeclarantCompleted ? CusDecSide.Declarant : CusDecSide.Consignee))))
            .Select(r => (r.Rank, r.Id)).ToHashSet();
    }

    // ── Scope and status helpers ──────────────────────────────────────────────

    private async Task<List<int>> MasterCompanyIdsAsync(CancellationToken ct)
    {
        var masterId = currentUser.MemberId;
        return await db.CompanyMemberMappings
            .Where(m => m.MemberId == masterId && !m.IsDeleted)
            .Select(m => m.CompanyId)
            .Distinct()
            .ToListAsync(ct);
    }

    /// <summary>
    /// Connected members: a request or a subscription under the companies. Masters and deleted
    /// members are excluded (the deleted filter comes from the Member query filter).
    /// </summary>
    private IQueryable<Member> MembersInScope(List<int> companyIds) =>
        db.Members.Where(m =>
            m.MemberType == MemberType.Member
            && !db.MemberUsers.Any(u => u.MemberId == m.MemberId && u.MemberType == MemberType.CompanyMasterMember)
            && (db.SubscriptionRequests.Any(r => r.MemberId == m.MemberId && r.IsDeleted != true
                                                && r.CompanyId != null && companyIds.Contains(r.CompanyId.Value))
                || db.MemberSubscriptions.Any(s => s.MemberId == m.MemberId && companyIds.Contains(s.CompanyId))));

    private async Task<bool> MemberInScopeAsync(long memberId, List<int> companyIds, CancellationToken ct)
        => await MembersInScope(companyIds).AnyAsync(m => m.MemberId == memberId, ct);

    private async Task<bool> ActivityVisibleAsync(long memberId, List<int> companyIds, CancellationToken ct)
        => await MemberInScopeAsync(memberId, companyIds, ct)
           && await db.MemberSubscriptions.AnyAsync(s => s.MemberId == memberId && companyIds.Contains(s.CompanyId), ct);

    /// <summary>
    /// Status filter as database predicates. Each one matches the badge chosen in
    /// <see cref="BuildSummariesAsync"/>, in the same priority order.
    /// </summary>
    private IQueryable<Member> ApplyStatus(
        IQueryable<Member> query, List<int> companyIds, DateTimeOffset today, MemberStatusFilter? status)
    {
        if (status is null) return query;

        var activeIds = db.MemberSubscriptions
            .Where(s => companyIds.Contains(s.CompanyId)
                        && s.MemberSubscriptionStatusEnum == (int)MemberSubscriptionStatusEnum.Activate
                        && s.ExpiryDate != null && s.ExpiryDate >= today)
            .Select(s => s.MemberId);
        var subscribedIds = db.MemberSubscriptions
            .Where(s => companyIds.Contains(s.CompanyId))
            .Select(s => s.MemberId);
        var pendingIds = db.SubscriptionRequests
            .Where(r => r.IsDeleted != true && r.CompanyId != null && companyIds.Contains(r.CompanyId.Value)
                        && r.SubscriptionRequestStatusEnum == (int)SubscriptionRequestStatusEnum.Pending)
            .Select(r => r.MemberId);
        var rejectedIds = db.SubscriptionRequests
            .Where(r => r.IsDeleted != true && r.CompanyId != null && companyIds.Contains(r.CompanyId.Value)
                        && r.SubscriptionRequestStatusEnum == (int)SubscriptionRequestStatusEnum.Rejected)
            .Select(r => r.MemberId);

        return status switch
        {
            MemberStatusFilter.Active => query.Where(m => activeIds.Contains(m.MemberId)),
            MemberStatusFilter.Pending => query.Where(m =>
                !activeIds.Contains(m.MemberId) && pendingIds.Contains(m.MemberId)),
            MemberStatusFilter.Inactive => query.Where(m =>
                !activeIds.Contains(m.MemberId) && !pendingIds.Contains(m.MemberId)
                && subscribedIds.Contains(m.MemberId)),
            MemberStatusFilter.Rejected => query.Where(m =>
                !activeIds.Contains(m.MemberId) && !pendingIds.Contains(m.MemberId)
                && !subscribedIds.Contains(m.MemberId) && rejectedIds.Contains(m.MemberId)),
            _ => query,
        };
    }

    /// <summary>
    /// Builds per-member status, counts, last login and flags for a page of members, using one
    /// query per data kind (no per-row queries).
    /// </summary>
    private async Task<Dictionary<long, MemberSummary>> BuildSummariesAsync(
        List<long> memberIds, List<int> companyIds, DateTimeOffset today, DateTimeOffset now, CancellationToken ct)
    {
        var subs = memberIds.Count == 0 ? new List<SubRow>() : await db.MemberSubscriptions
            .Where(s => memberIds.Contains(s.MemberId) && companyIds.Contains(s.CompanyId))
            .Select(s => new SubRow(s.MemberId, s.MemberSubscriptionStatusEnum, s.ExpiryDate, s.StartDate))
            .ToListAsync(ct);

        var requests = memberIds.Count == 0 ? new List<ReqRow>() : await db.SubscriptionRequests
            .Where(r => memberIds.Contains(r.MemberId) && r.IsDeleted != true
                        && r.CompanyId != null && companyIds.Contains(r.CompanyId.Value))
            .Select(r => new ReqRow(r.MemberId, r.SubscriptionRequestStatusEnum))
            .ToListAsync(ct);

        var subsByMember = subs.ToLookup(s => s.MemberId);
        var requestsByMember = requests.ToLookup(r => r.MemberId);

        // Activity is visible only for members with a subscription under these companies.
        var visibleIds = subsByMember.Select(g => g.Key).ToList();

        var loginAggs = visibleIds.Count == 0 ? new List<LoginAgg>() : await db.MemberUserLoginDetails
            .Where(l => visibleIds.Contains(l.MemberId))
            .GroupBy(l => l.MemberId)
            .Select(g => new LoginAgg(g.Key, g.Max(x => x.LoginDateTime), g.Count()))
            .ToListAsync(ct);
        var loginsByMember = loginAggs.ToDictionary(a => a.MemberId);

        var since = now - MemberActivityRules.LookBack;
        var sinceUtc = since.UtcDateTime;

        var failed = visibleIds.Count == 0 ? new List<TimedRow>() : await db.MemberActivityLogs
            .Where(a => a.MemberId != null && visibleIds.Contains(a.MemberId.Value)
                        && a.Activity == LoginFailed && a.LogDateTime != null && a.LogDateTime >= since)
            .Select(a => new TimedRow(a.MemberId!.Value, a.LogDateTime!.Value))
            .ToListAsync(ct);

        var locked = visibleIds.Count == 0 ? new List<TimedRow>() : await db.MemberActivityLogs
            .Where(a => a.MemberId != null && visibleIds.Contains(a.MemberId.Value)
                        && a.Activity == AccountLocked && a.LogDateTime != null && a.LogDateTime >= since)
            .Select(a => new TimedRow(a.MemberId!.Value, a.LogDateTime!.Value))
            .ToListAsync(ct);

        // Disclaims count only on a CusDec side that belongs to one of these companies.
        var declarantDisclaims = visibleIds.Count == 0 ? new List<TimedRow>() : await db.CusDecs
            .Where(c => c.DeclarantCompanyId != null && companyIds.Contains(c.DeclarantCompanyId.Value)
                        && c.DeclarantDisclaimedById != null && visibleIds.Contains(c.DeclarantDisclaimedById.Value)
                        && c.DeclarantDisclaimedDateTime != null && c.DeclarantDisclaimedDateTime >= sinceUtc)
            .Select(c => new TimedRow(c.DeclarantDisclaimedById!.Value,
                new DateTimeOffset(DateTime.SpecifyKind(c.DeclarantDisclaimedDateTime!.Value, DateTimeKind.Utc))))
            .ToListAsync(ct);

        var consigneeDisclaims = visibleIds.Count == 0 ? new List<TimedRow>() : await db.CusDecs
            .Where(c => c.ConsigneeCompanyId != null && companyIds.Contains(c.ConsigneeCompanyId.Value)
                        && c.ConsigneeDisclaimedById != null && visibleIds.Contains(c.ConsigneeDisclaimedById.Value)
                        && c.ConsigneeDisclaimedDateTime != null && c.ConsigneeDisclaimedDateTime >= sinceUtc)
            .Select(c => new TimedRow(c.ConsigneeDisclaimedById!.Value,
                new DateTimeOffset(DateTime.SpecifyKind(c.ConsigneeDisclaimedDateTime!.Value, DateTimeKind.Utc))))
            .ToListAsync(ct);

        var failedByMember = failed.ToLookup(x => x.MemberId);
        var lockedByMember = locked.ToLookup(x => x.MemberId);
        var disclaimsByMember = declarantDisclaims.Concat(consigneeDisclaims).ToLookup(x => x.MemberId);

        var result = new Dictionary<long, MemberSummary>();
        foreach (var id in memberIds)
        {
            var memberSubs = subsByMember[id].ToList();
            var memberReqs = requestsByMember[id].ToList();

            var activeSub = memberSubs.Any(s => SubscriptionUsability.IsActiveForDisplay(s.StatusEnum, s.ExpiryDate, today));
            var pending = memberReqs.Any(r => r.Status == (int)SubscriptionRequestStatusEnum.Pending);
            var rejected = memberReqs.Any(r => r.Status == (int)SubscriptionRequestStatusEnum.Rejected);

            var label = activeSub ? "Active"
                : pending ? "Pending"
                : memberSubs.Count > 0 ? LatestSubscriptionLabel(memberSubs, today)
                : rejected ? "Rejected"
                : "Cancelled";

            var visible = memberSubs.Count > 0;
            loginsByMember.TryGetValue(id, out var login);

            MemberFlagsDto? flags = visible
                ? MemberFlagCalculator.Calculate(
                    now,
                    failedByMember[id].Select(x => x.At),
                    lockedByMember[id].Select(x => x.At),
                    disclaimsByMember[id].Select(x => x.At))
                : null;

            result[id] = new MemberSummary(
                label, memberSubs.Count, memberReqs.Count, visible,
                visible ? login?.LastLogin : null,
                visible ? (int?)(login?.Count ?? 0) : null,
                flags);
        }

        return result;
    }

    private static string CusDecDetail(string side, CusDecRow r)
    {
        var number = string.IsNullOrWhiteSpace(r.Number) ? $"CusDec #{r.Id}" : $"CusDec {r.Number}";
        return $"{side} side · {number}";
    }

    private static string LatestSubscriptionLabel(List<SubRow> subs, DateTimeOffset today)
    {
        var latest = subs.OrderByDescending(s => s.StartDate).First();
        return SubscriptionLabel(latest.StatusEnum, latest.ExpiryDate, today);
    }

    private static string SubscriptionLabel(int status, DateTimeOffset? expiry, DateTimeOffset today)
    {
        // Same rule as the Master dashboard (DashboardCalculator.cs:132): expired by status, or past expiry in any status.
        if (SubscriptionUsability.IsExpiredForDisplay(status, expiry, today)) return "Expired";

        return status switch
        {
            (int)MemberSubscriptionStatusEnum.PaymentPending => "Payment pending",
            (int)MemberSubscriptionStatusEnum.Activate => "Active",
            (int)MemberSubscriptionStatusEnum.Deactivate => "Deactivated",
            (int)MemberSubscriptionStatusEnum.Suspended => "Suspended",
            _ => "Unknown",
        };
    }

    private static string AccountLabel(string? activity) => activity switch
    {
        nameof(MemberActivityEvent.LoginSucceeded) => "Logged in",
        nameof(MemberActivityEvent.LoginFailed) => "Failed login",
        nameof(MemberActivityEvent.AccountLocked) => "Account locked",
        nameof(MemberActivityEvent.Logout) => "Logged out",
        nameof(MemberActivityEvent.PasswordChanged) => "Password changed",
        nameof(MemberActivityEvent.PasswordResetRequested) => "Password reset requested",
        nameof(MemberActivityEvent.PasswordReset) => "Password reset",
        nameof(MemberActivityEvent.NotificationEmailChanged) => "Notification email changed",
        nameof(MemberActivityEvent.PasswordChangeFailed) => "Failed password change",
        nameof(MemberActivityEvent.AccountUnlocked) => "Account unlocked",
        nameof(MemberActivityEvent.MasterActivated) => "Master account activated",
        nameof(MemberActivityEvent.SignupCompleted) => "Signed up",
        nameof(MemberActivityEvent.LoginOtpEnabled) => "Sign-in code turned on",
        nameof(MemberActivityEvent.LoginOtpDisabled) => "Sign-in code turned off",
        nameof(MemberActivityEvent.LoginOtpChangeFailed) => "Failed sign-in code change",
        nameof(MemberActivityEvent.AutoCompleteEnabled) => "Auto-complete turned on",
        nameof(MemberActivityEvent.AutoCompleteDisabled) => "Auto-complete turned off",
        nameof(MemberActivityEvent.PersonalDetailsChanged) => "Personal details changed",
        _ => activity ?? "Unknown",
    };

    private async Task<Dictionary<long, string>> ActorNamesAsync(List<long> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return new Dictionary<long, string>();
        var rows = await db.Members
            .Where(m => ids.Contains(m.MemberId))
            .Select(m => new MemberRow(m.MemberId, m.FirstName, m.LastName, m.Email))
            .ToListAsync(ct);
        return rows.ToDictionary(m => m.MemberId, DisplayName);
    }

    /// <summary>
    /// Newest-first page plus the full count, in two queries. Ties on time break on id, so the
    /// order is total and the same in every page.
    /// </summary>
    private static async Task<(int Total, List<TRow> Items)> NewestAsync<TEntity, TTime, TRow>(
        NewestSource<TEntity, TTime, TRow> source, int take, CancellationToken ct)
    {
        var total = await source.Entities.CountAsync(ct);
        if (total == 0 || take <= 0) return (total, new List<TRow>());
        var items = await source.Newest(take).ToListAsync(ct);
        return (total, items);
    }

    // ── Activity sources: one entity query each, with the keys and projection for its page ──

    /// <summary>
    /// The newest page of one activity source. Order and Take run on the entity, so the database
    /// sorts and limits; the row record is built from the entity in the same SELECT. Ordering on a
    /// projected record does not translate, so the projection always comes last.
    /// </summary>
    internal sealed record NewestSource<TEntity, TTime, TRow>(
        IQueryable<TEntity> Entities,
        Expression<Func<TEntity, TTime>> Time,
        Expression<Func<TEntity, long>> Id,
        Expression<Func<TEntity, TRow>> Project)
    {
        public IQueryable<TRow> Newest(int take) =>
            Entities.OrderByDescending(Time).ThenBy(Id).Take(take).Select(Project);
    }

    internal static NewestSource<MemberActivityLog, DateTimeOffset, AccountRow> AccountSource(
        CdnsDbContext db, long memberId) =>
        new(db.MemberActivityLogs
                .Where(a => a.MemberId == memberId && a.LogDateTime != null && AccountEvents.Contains(a.Activity)),
            a => a.LogDateTime!.Value,
            a => a.MemberActivityLogId,
            a => new AccountRow(a.LogDateTime!.Value, a.Activity!, a.MemberActivityLogId));

    /// <summary>Ranks 2-7: CusDec acknowledge, disclaim and complete, per side, for this company's CusDecs only.</summary>
    internal static List<(int Rank, string Side, string Action, NewestSource<CusDec, DateTime, CusDecRow> Source)>
        CusDecSources(CdnsDbContext db, long memberId, List<int> companyIds) =>
    [
        (2, "Declarant", "Acknowledged", new(
            db.CusDecs.Where(c => c.DeclarantCompanyId != null && companyIds.Contains(c.DeclarantCompanyId.Value)
                                  && c.DeclarantClaimedById == memberId && c.DeclarantClaimedDateTime != null),
            c => c.DeclarantClaimedDateTime!.Value, c => c.CusDecId,
            c => new CusDecRow(c.DeclarantClaimedDateTime!.Value, c.CusDecId, c.CusDecNumber))),
        (3, "Declarant", "Disclaimed", new(
            db.CusDecs.Where(c => c.DeclarantCompanyId != null && companyIds.Contains(c.DeclarantCompanyId.Value)
                                  && c.DeclarantDisclaimedById == memberId && c.DeclarantDisclaimedDateTime != null),
            c => c.DeclarantDisclaimedDateTime!.Value, c => c.CusDecId,
            c => new CusDecRow(c.DeclarantDisclaimedDateTime!.Value, c.CusDecId, c.CusDecNumber))),
        (RankDeclarantCompleted, "Declarant", "Completed", new(
            db.CusDecs.Where(c => c.DeclarantCompanyId != null && companyIds.Contains(c.DeclarantCompanyId.Value)
                                  && c.DeclarantCompletedById == memberId && c.DeclarantCompletedDateTime != null),
            c => c.DeclarantCompletedDateTime!.Value, c => c.CusDecId,
            c => new CusDecRow(c.DeclarantCompletedDateTime!.Value, c.CusDecId, c.CusDecNumber))),
        (5, "Consignee", "Acknowledged", new(
            db.CusDecs.Where(c => c.ConsigneeCompanyId != null && companyIds.Contains(c.ConsigneeCompanyId.Value)
                                  && c.ConsigneeClaimedById == memberId && c.ConsigneeClaimedDateTime != null),
            c => c.ConsigneeClaimedDateTime!.Value, c => c.CusDecId,
            c => new CusDecRow(c.ConsigneeClaimedDateTime!.Value, c.CusDecId, c.CusDecNumber))),
        (6, "Consignee", "Disclaimed", new(
            db.CusDecs.Where(c => c.ConsigneeCompanyId != null && companyIds.Contains(c.ConsigneeCompanyId.Value)
                                  && c.ConsigneeDisclaimedById == memberId && c.ConsigneeDisclaimedDateTime != null),
            c => c.ConsigneeDisclaimedDateTime!.Value, c => c.CusDecId,
            c => new CusDecRow(c.ConsigneeDisclaimedDateTime!.Value, c.CusDecId, c.CusDecNumber))),
        (RankConsigneeCompleted, "Consignee", "Completed", new(
            db.CusDecs.Where(c => c.ConsigneeCompanyId != null && companyIds.Contains(c.ConsigneeCompanyId.Value)
                                  && c.ConsigneeCompletedById == memberId && c.ConsigneeCompletedDateTime != null),
            c => c.ConsigneeCompletedDateTime!.Value, c => c.CusDecId,
            c => new CusDecRow(c.ConsigneeCompletedDateTime!.Value, c.CusDecId, c.CusDecNumber))),
    ];

    /// <summary>Rank 8: requests this member made to these companies (cancelled requests are excluded).</summary>
    internal static NewestSource<SubscriptionRequest, DateTimeOffset, RequestedRow> RequestedSource(
        CdnsDbContext db, long memberId, List<int> companyIds) =>
        new(db.SubscriptionRequests
                .Where(r => r.MemberId == memberId && r.IsDeleted != true
                            && r.CompanyId != null && companyIds.Contains(r.CompanyId.Value)),
            r => r.RequestedDateTime,
            r => r.SubscriptionRequestId,
            r => new RequestedRow(r.RequestedDateTime, r.SubscriptionRequestNumber, r.SubscriptionRequestId));

    /// <summary>Rank 9: approvals and rejections of this member's requests.</summary>
    internal static NewestSource<SubscriptionRequest, DateTimeOffset, RespondedRow> RespondedSource(
        CdnsDbContext db, long memberId, List<int> companyIds) =>
        new(db.SubscriptionRequests
                .Where(r => r.MemberId == memberId && r.IsDeleted != true
                            && r.CompanyId != null && companyIds.Contains(r.CompanyId.Value)
                            && r.ResponderId != null && r.RespondDateTime != null
                            && (r.SubscriptionRequestStatusEnum == (int)SubscriptionRequestStatusEnum.Approved
                                || r.SubscriptionRequestStatusEnum == (int)SubscriptionRequestStatusEnum.Rejected)),
            r => r.RespondDateTime!.Value,
            r => r.SubscriptionRequestId,
            r => new RespondedRow(
                r.RespondDateTime!.Value, r.ResponderId!.Value, r.SubscriptionRequestStatusEnum!.Value,
                r.SubscriptionRequestNumber, r.SubscriptionRequestId));

    /// <summary>Rank 10: deactivations by the Master (or an administrator), from the status history.</summary>
    internal static NewestSource<MemberSubscriptionStatusHistory, DateTimeOffset, DeactivatedRow> DeactivatedSource(
        CdnsDbContext db, long memberId, List<int> companyIds) =>
        new(db.MemberSubscriptionStatusHistories
                .Where(h => h.MemberSubscription.MemberId == memberId
                            && companyIds.Contains(h.MemberSubscription.CompanyId)
                            && h.MemberSubscriptionStatusEnum == (int)MemberSubscriptionStatusEnum.Deactivate),
            h => h.CreatedDateTime,
            h => h.MemberSubscriptionStatusHistoryId,
            h => new DeactivatedRow(
                h.CreatedDateTime, h.MasterMemberId, h.EmployeeId, h.Comment, h.MemberSubscriptionStatusHistoryId));

    private static DateTimeOffset ToUtc(DateTime value)
        => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static string DisplayName(MemberRow m)
    {
        var name = ((m.FirstName ?? "") + " " + (m.LastName ?? "")).Trim();
        return name.Length > 0 ? name : "—";
    }

    // ── Private projections and summaries ─────────────────────────────────────

    private sealed record MemberRow(long MemberId, string? FirstName, string? LastName, string? Email);
    private sealed record SubRow(long MemberId, int StatusEnum, DateTimeOffset? ExpiryDate, DateTimeOffset StartDate);
    private sealed record ReqRow(long MemberId, int? Status);
    private sealed record LoginAgg(long MemberId, DateTimeOffset? LastLogin, int Count);
    private sealed record LoginRow(long Id, DateTimeOffset LoginDateTime, string? UserAgent);
    private sealed record TimedRow(long MemberId, DateTimeOffset At);
    private sealed record SubscriptionRow(
        long Id, string? Number, string Name, int TypeEnum, DateTimeOffset StartDate, DateTimeOffset? ExpiryDate, int StatusEnum);
    // Internal: the activity source builders (and the tests that translate them) return these.
    internal sealed record AccountRow(DateTimeOffset At, string Activity, long Id);
    internal sealed record CusDecRow(DateTime At, long Id, string? Number);
    internal sealed record RequestedRow(DateTimeOffset At, string? Number, long Id);
    internal sealed record RespondedRow(DateTimeOffset At, long ResponderId, int Status, string? Number, long Id);
    internal sealed record DeactivatedRow(DateTimeOffset At, long? MasterMemberId, long? EmployeeId, string? Comment, long Id);
    // Source ranks fix the order of sources that share a timestamp (see GetActivityAsync).
    private const int RankAccount = 1;
    private const int RankDeclarantCompleted = 4;
    private const int RankConsigneeCompleted = 7;
    private const int RankRequested = 8;
    private const int RankResponded = 9;
    private const int RankDeactivated = 10;

    private sealed record ActivityRow(
        DateTimeOffset At, int Rank, long Id, string Category, string Action, long? ActorId, string ActorFallback, string? Detail);
    private sealed record MemberSummary(
        string StatusLabel, int SubscriptionCount, int RequestCount, bool ActivityVisible,
        DateTimeOffset? LastLogin, int? LoginCount, MemberFlagsDto? Flags);
}
