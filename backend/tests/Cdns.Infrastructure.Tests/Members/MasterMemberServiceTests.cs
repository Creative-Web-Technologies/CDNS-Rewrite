using Cdns.Application.Feature.Members;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Services.Members;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cdns.Infrastructure.Tests.Members;

public class MasterMemberServiceTests
{
    private static MasterMemberService ServiceFor(Cdns.Infrastructure.Persistence.CdnsDbContext db, long masterId)
        => new(db, new FakeMasterUser(masterId), new FakeBusinessClock(MasterMemberSeed.Now),
            NullLogger<MasterMemberService>.Instance);

    // ── Scope: who is listed and who is reachable ─────────────────────────────

    [Fact]
    public async Task List_ContainsConnectedMembers_ButNotMastersDeletedOrOtherCompanyMembers()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var result = await ServiceFor(db, MasterMemberSeed.MasterA).GetMembersAsync(null, null, 1, 20);

        Assert.Equal(4, result.TotalCount);
        Assert.Equal(["Alice Perera", "Carol Silva", "Dan Jayasuriya", "Frank Expired"],
            result.Items.Select(i => i.Name).ToArray());
    }

    [Fact]
    public async Task Detail_ReturnsNull_ForMemberOfAnotherCompany()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var svc = ServiceFor(db, MasterMemberSeed.MasterA);

        Assert.Null(await svc.GetMemberAsync(MasterMemberSeed.Bob));
        Assert.Null(await svc.GetSubscriptionsAsync(MasterMemberSeed.Bob, 1, 20));
        Assert.Null(await svc.GetLoginsAsync(MasterMemberSeed.Bob, 1, 10));
        Assert.Null(await svc.GetActivityAsync(MasterMemberSeed.Bob, 1, 20));
    }

    [Fact]
    public async Task Detail_ReturnsNull_ForMastersDeletedAndUnknownMembers()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var svc = ServiceFor(db, MasterMemberSeed.MasterA);

        Assert.Null(await svc.GetMemberAsync(MasterMemberSeed.MasterC));
        Assert.Null(await svc.GetMemberAsync(MasterMemberSeed.Eve));
        Assert.Null(await svc.GetMemberAsync(9999));
    }

    [Fact]
    public async Task Detail_IsScopedToTheCallingMastersCompanies()
    {
        // Alice has a subscription under company B, so Master B sees her. Carol is only under company A.
        await using var db = await MasterMemberSeed.SeedAsync();
        var svc = ServiceFor(db, MasterMemberSeed.MasterB);

        Assert.NotNull(await svc.GetMemberAsync(MasterMemberSeed.Alice));
        Assert.Null(await svc.GetMemberAsync(MasterMemberSeed.Carol));
    }

    // ── Activity visibility: only members with a subscription under this company ──

    [Fact]
    public async Task PendingOnlyAndRejectedOnlyMembers_ShowNoActivityOrLogins()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var svc = ServiceFor(db, MasterMemberSeed.MasterA);

        var list = await svc.GetMembersAsync(null, null, 1, 20);
        foreach (var id in new[] { MasterMemberSeed.Carol, MasterMemberSeed.Dan })
        {
            var row = list.Items.Single(i => i.MemberId == id);
            Assert.False(row.ActivityVisible);
            Assert.Null(row.LastLoginDateTime);
            Assert.Null(row.LoginCount);
            Assert.Null(row.Flags);

            var detail = await svc.GetMemberAsync(id);
            Assert.NotNull(detail);
            Assert.False(detail!.ActivityVisible);
            Assert.NotNull(detail.ActivityHiddenReason);
            Assert.Null(detail.LastLoginDateTime);
            Assert.Null(detail.LoginCount);
            Assert.Null(detail.Flags);

            // The endpoints for logins and activity return null, which the controller maps to 404.
            Assert.Null(await svc.GetLoginsAsync(id, 1, 10));
            Assert.Null(await svc.GetActivityAsync(id, 1, 20));
        }
    }

    [Fact]
    public async Task PendingOnlyMember_StillShowsRequestsInSubscriptionsTab_AsEmpty()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var result = await ServiceFor(db, MasterMemberSeed.MasterA)
            .GetSubscriptionsAsync(MasterMemberSeed.Carol, 1, 20);

        Assert.NotNull(result);
        Assert.Equal(0, result!.TotalCount);
    }

    [Fact]
    public async Task Badges_ReflectTheStatusRules()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var list = await ServiceFor(db, MasterMemberSeed.MasterA).GetMembersAsync(null, null, 1, 20);

        Assert.Equal("Active", list.Items.Single(i => i.MemberId == MasterMemberSeed.Alice).StatusLabel);
        Assert.Equal("Pending", list.Items.Single(i => i.MemberId == MasterMemberSeed.Carol).StatusLabel);
        Assert.Equal("Rejected", list.Items.Single(i => i.MemberId == MasterMemberSeed.Dan).StatusLabel);
        Assert.Equal("Expired", list.Items.Single(i => i.MemberId == MasterMemberSeed.Frank).StatusLabel);
    }

    // ── Logins and last login (visible member) ────────────────────────────────

    [Fact]
    public async Task VisibleMember_ShowsLoginCountLastLoginAndDeviceWithoutIp()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var svc = ServiceFor(db, MasterMemberSeed.MasterA);

        var detail = await svc.GetMemberAsync(MasterMemberSeed.Alice);
        Assert.True(detail!.ActivityVisible);
        Assert.Null(detail.ActivityHiddenReason);
        Assert.Equal(2, detail.LoginCount);
        Assert.Equal(MasterMemberSeed.Now.AddDays(-1), detail.LastLoginDateTime);

        var logins = await svc.GetLoginsAsync(MasterMemberSeed.Alice, 1, 10);
        Assert.Equal(2, logins!.TotalCount);
        Assert.All(logins.Items, l => Assert.Equal("Chrome on Windows", l.Device));
    }

    [Fact]
    public async Task Logins_PageSizeOutsideTheAllowedSet_FallsBackToTen()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var logins = await ServiceFor(db, MasterMemberSeed.MasterA)
            .GetLoginsAsync(MasterMemberSeed.Alice, 1, 7);

        Assert.Equal(10, logins!.PageSize);
    }

    // ── Unusual activity flags (counts and last times, 7-day look-back) ───────

    [Fact]
    public async Task Flags_ReportRepeatedFailures_LockoutAndManyDisclaims_ForCompanyAOnly()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var flags = (await ServiceFor(db, MasterMemberSeed.MasterA)
            .GetMemberAsync(MasterMemberSeed.Alice))!.Flags!;

        Assert.True(flags.AnyFlagged);

        Assert.True(flags.RepeatedFailedLogins.Flagged);
        Assert.Equal(3, flags.RepeatedFailedLogins.CountLast7Days);
        Assert.Equal(MasterMemberSeed.Now.AddMinutes(-50), flags.RepeatedFailedLogins.LastTriggeredAt);

        Assert.True(flags.AccountLockout.Flagged);
        Assert.Equal(1, flags.AccountLockout.CountLast7Days);
        Assert.Equal(MasterMemberSeed.Now.AddHours(-2), flags.AccountLockout.LastTriggeredAt);

        // Five company A disclaims at threshold. The three company B disclaims are not counted.
        Assert.True(flags.ManyDisclaims.Flagged);
        Assert.Equal(5, flags.ManyDisclaims.CountLast7Days);
        Assert.Equal(MasterMemberSeed.Now.AddMinutes(-5), flags.ManyDisclaims.LastTriggeredAt);
    }

    [Fact]
    public async Task Flags_ListRow_MatchesDetailFlags()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var svc = ServiceFor(db, MasterMemberSeed.MasterA);

        var row = (await svc.GetMembersAsync(null, null, 1, 20)).Items.Single(i => i.MemberId == MasterMemberSeed.Alice);
        var detail = await svc.GetMemberAsync(MasterMemberSeed.Alice);

        Assert.Equal(detail!.Flags, row.Flags);
    }

    [Fact]
    public async Task Flags_NotRaised_ForMemberBelowThresholds()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var flags = (await ServiceFor(db, MasterMemberSeed.MasterA)
            .GetMemberAsync(MasterMemberSeed.Frank))!.Flags!;

        Assert.False(flags.AnyFlagged);
        Assert.Equal(0, flags.RepeatedFailedLogins.CountLast7Days);
    }

    // ── Another company's data never appears ──────────────────────────────────

    [Fact]
    public async Task OtherCompaniesCusDecAndSubscriptions_NeverAppear()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var svc = ServiceFor(db, MasterMemberSeed.MasterA);

        var subs = await svc.GetSubscriptionsAsync(MasterMemberSeed.Alice, 1, 20);
        Assert.Equal(1, subs!.TotalCount);
        Assert.Equal("MS-100", subs.Items.Single().SubscriptionNumber);

        var activity = await svc.GetActivityAsync(MasterMemberSeed.Alice, 1, 50);
        var details = activity!.Items.Select(i => i.Detail ?? string.Empty).ToArray();
        Assert.DoesNotContain(details, d => d.Contains("CD-OTHER-COMPANY"));
        Assert.DoesNotContain(details, d => d.Contains("CD-206") || d.Contains("CD-207") || d.Contains("CD-208"));
        Assert.DoesNotContain(activity.Items, i => i.Action == "Deactivated" && i.Detail == "Other company");
    }

    // ── Activity feed ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Activity_MergesAccountCusDecAndSubscriptionEvents_NewestFirst()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var activity = await ServiceFor(db, MasterMemberSeed.MasterA)
            .GetActivityAsync(MasterMemberSeed.Alice, 1, 50);

        // 3 failed logins, lockout, logout (5); 5 disclaims, 1 completed, 1 consignee acknowledged (7);
        // 1 request, 1 approval, 1 deactivation (3). Company B rows are excluded.
        Assert.Equal(15, activity!.TotalCount);
        Assert.Equal(15, activity.Items.Count);

        var actions = activity.Items.Select(i => i.Action).ToHashSet();
        Assert.Contains("Failed login", actions);
        Assert.Contains("Account locked", actions);
        Assert.Contains("Logged out", actions);
        Assert.Contains("Acknowledged", actions);
        Assert.Contains("Disclaimed", actions);
        Assert.Contains("Completed", actions);
        Assert.Contains("Requested", actions);
        Assert.Contains("Approved", actions);
        Assert.Contains("Deactivated", actions);

        for (var i = 1; i < activity.Items.Count; i++)
            Assert.True(activity.Items[i - 1].OccurredAt >= activity.Items[i].OccurredAt);

        Assert.Equal("Member", activity.Items.First(i => i.Action == "Logged out").Actor);
        Assert.Equal("Master Alpha", activity.Items.First(i => i.Action == "Approved").Actor);
        Assert.Equal("Master Alpha", activity.Items.First(i => i.Action == "Deactivated").Actor);
        Assert.Equal("Reported", activity.Items.First(i => i.Action == "Deactivated").Detail);
    }

    [Fact]
    public async Task Activity_ShowsFailedPasswordChangeAndAccountUnlocked()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        foreach (var e in new[] { MemberActivityEvent.PasswordChangeFailed, MemberActivityEvent.AccountUnlocked })
            db.MemberActivityLogs.Add(new MemberActivityLog
            {
                MemberId = MasterMemberSeed.Alice, Activity = e.ToString(), LogDateTime = MasterMemberSeed.Now,
            });
        await db.SaveChangesAsync();

        var activity = await ServiceFor(db, MasterMemberSeed.MasterA)
            .GetActivityAsync(MasterMemberSeed.Alice, 1, 50);

        foreach (var label in new[] { "Failed password change", "Account unlocked" })
        {
            var item = Assert.Single(activity!.Items, i => i.Action == label);
            Assert.Equal("Account", item.Category);
            Assert.Equal("Member", item.Actor);
        }
    }

    [Fact]
    public async Task Activity_EveryAccountEvent_HasAReadableLabel()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        db.MemberActivityLogs.RemoveRange(db.MemberActivityLogs);
        foreach (var e in Enum.GetValues<MemberActivityEvent>())
            db.MemberActivityLogs.Add(new MemberActivityLog
            {
                MemberId = MasterMemberSeed.Alice, Activity = e.ToString(), LogDateTime = MasterMemberSeed.Now,
            });
        await db.SaveChangesAsync();

        var labels = (await ServiceFor(db, MasterMemberSeed.MasterA).GetActivityAsync(MasterMemberSeed.Alice, 1, 100))!
            .Items.Where(i => i.Category == "Account").Select(i => i.Action).ToList();

        // Every event but CusDecAutoCompleted and CusDecReleased, which belong to one company
        // (CusDecAutoCompleteTests and CusDecReleasePostgresTests).
        Assert.Equal(Enum.GetValues<MemberActivityEvent>().Length - 2, labels.Count);
        Assert.Contains("Master account activated", labels);
        Assert.Contains("Signed up", labels);
        Assert.Contains("Sign-in code turned on", labels);
        Assert.Contains("Auto-complete turned on", labels);
        Assert.Contains("Auto-complete turned off", labels);
        Assert.Contains("Personal details changed", labels);
        Assert.Empty(labels.Intersect(Enum.GetNames<MemberActivityEvent>())); // no raw event name is shown
    }

    [Fact]
    public async Task Activity_Paging_SlicesOneConsistentFeed()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var svc = ServiceFor(db, MasterMemberSeed.MasterA);

        var full = await svc.GetActivityAsync(MasterMemberSeed.Alice, 1, 100);
        var first = await svc.GetActivityAsync(MasterMemberSeed.Alice, 1, 4);
        var second = await svc.GetActivityAsync(MasterMemberSeed.Alice, 2, 4);
        var last = await svc.GetActivityAsync(MasterMemberSeed.Alice, 4, 4);

        Assert.Equal(15, first!.TotalCount);
        Assert.Equal(4, first.Items.Count);
        Assert.Equal(4, second!.Items.Count);
        Assert.Equal(3, last!.Items.Count);

        var paged = first.Items.Concat(second.Items).Concat((await svc.GetActivityAsync(MasterMemberSeed.Alice, 3, 4))!.Items)
            .Concat(last.Items).ToList();
        Assert.Equal(full!.Items.Select(i => (i.Action, i.OccurredAt)), paged.Select(i => (i.Action, i.OccurredAt)));
    }

    [Fact]
    public async Task Activity_SameTimestampsAcrossSources_PagesNeverRepeatOrSkip()
    {
        await using var db = await MasterMemberSeed.SeedAsync();

        // Several rows from different sources at exactly the same instant.
        var tie = MasterMemberSeed.Now.AddHours(-5);
        db.MemberActivityLogs.AddRange(
            MasterMemberSeed.Activity(20, MasterMemberSeed.Alice, "Logout", tie),
            MasterMemberSeed.Activity(21, MasterMemberSeed.Alice, "PasswordChanged", tie));
        db.CusDecs.AddRange(
            MasterMemberSeed.CusDec(310, declarantCompany: MasterMemberSeed.CompanyA,
                declarantDisclaimedBy: MasterMemberSeed.Alice, declarantDisclaimedAt: tie),
            MasterMemberSeed.CusDec(311, declarantCompany: MasterMemberSeed.CompanyA,
                declarantDisclaimedBy: MasterMemberSeed.Alice, declarantDisclaimedAt: tie));
        db.MemberSubscriptionStatusHistories.Add(new MemberSubscriptionStatusHistory
        {
            MemberSubscriptionStatusHistoryId = 50, MemberSubscriptionId = 100,
            MemberSubscriptionStatusEnum = (int)MemberSubscriptionStatusEnum.Deactivate,
            MasterMemberId = MasterMemberSeed.MasterA, Comment = "Same instant", CreatedDateTime = tie,
        });
        await db.SaveChangesAsync();

        var svc = ServiceFor(db, MasterMemberSeed.MasterA);
        var full = await svc.GetActivityAsync(MasterMemberSeed.Alice, 1, 100);
        var expected = full!.Items.Select(i => i.Key).ToList();

        Assert.Equal(expected.Count, expected.Distinct().Count());
        Assert.Equal(full.TotalCount, expected.Count);

        foreach (var pageSize in new[] { 1, 2, 3, 5, 7 })
        {
            var collected = new List<string>();
            var pages = (int)Math.Ceiling(full.TotalCount / (double)pageSize);
            for (var page = 1; page <= pages; page++)
            {
                var result = await svc.GetActivityAsync(MasterMemberSeed.Alice, page, pageSize);
                collected.AddRange(result!.Items.Select(i => i.Key));
            }

            Assert.Equal(expected, collected);
        }
    }

    [Fact]
    public async Task Badge_PastExpiryDeactivated_ShowsExpired_LikeTheMasterDashboard()
    {
        // DashboardCalculator.cs:132 counts any status with a past expiry as expired.
        await using var db = await MasterMemberSeed.SeedAsync();
        var frankSub = await db.MemberSubscriptions.SingleAsync(s => s.MemberSubscriptionId == 104);
        frankSub.MemberSubscriptionStatusEnum = (int)MemberSubscriptionStatusEnum.Deactivate;
        await db.SaveChangesAsync();

        var svc = ServiceFor(db, MasterMemberSeed.MasterA);
        var row = (await svc.GetMembersAsync(null, null, 1, 20)).Items.Single(i => i.MemberId == MasterMemberSeed.Frank);
        var inactive = await svc.GetMembersAsync(null, MemberStatusFilter.Inactive, 1, 20);

        Assert.Equal("Expired", row.StatusLabel);
        Assert.Contains(inactive.Items, i => i.MemberId == MasterMemberSeed.Frank);
    }

    [Fact]
    public async Task Activity_EmptyPage_ReturnsTotalButNoItems()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var page = await ServiceFor(db, MasterMemberSeed.MasterA)
            .GetActivityAsync(MasterMemberSeed.Alice, 99, 20);

        Assert.Equal(15, page!.TotalCount);
        Assert.Empty(page.Items);
    }

    // ── Filters and paging on the list ────────────────────────────────────────

    [Theory]
    [InlineData(MemberStatusFilter.Active, "Alice Perera")]
    [InlineData(MemberStatusFilter.Pending, "Carol Silva")]
    [InlineData(MemberStatusFilter.Inactive, "Frank Expired")]
    [InlineData(MemberStatusFilter.Rejected, "Dan Jayasuriya")]
    public async Task StatusFilter_ReturnsOnlyMatchingMembers(MemberStatusFilter filter, string expectedName)
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var result = await ServiceFor(db, MasterMemberSeed.MasterA).GetMembersAsync(null, filter, 1, 20);

        Assert.Equal(new[] { expectedName }, result.Items.Select(i => i.Name).ToArray());
    }

    [Fact]
    public async Task Search_MatchesNameAndEmail()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var svc = ServiceFor(db, MasterMemberSeed.MasterA);

        Assert.Single((await svc.GetMembersAsync("perera", null, 1, 20)).Items);
        Assert.Single((await svc.GetMembersAsync("CAROL@TEST", null, 1, 20)).Items);
    }

    [Fact]
    public async Task List_Paging_SlicesAndClamps()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var svc = ServiceFor(db, MasterMemberSeed.MasterA);

        var page1 = await svc.GetMembersAsync(null, null, 1, 2);
        var page2 = await svc.GetMembersAsync(null, null, 2, 2);
        var page3 = await svc.GetMembersAsync(null, null, 3, 2);

        Assert.Equal(4, page1.TotalCount);
        Assert.Equal(2, page1.Items.Count);
        Assert.Equal(2, page2.Items.Count);
        Assert.Empty(page3.Items);

        var clamped = await svc.GetMembersAsync(null, null, 0, 500);
        Assert.Equal(1, clamped.Page);
        Assert.Equal(100, clamped.PageSize);
    }
}
