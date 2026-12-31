using System.Text.Json;
using Cdns.Api.Controllers;
using Cdns.Application.Feature.Cusdec;
using Cdns.Application.Feature.Members;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Members;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cdns.Infrastructure.Tests;

/// <summary>
/// A Master releasing a member's unfinished CusDecs, on PostgreSQL. The people are those of
/// <see cref="AutoCompleteWorld"/>: Marty is the Master of Acme (declarant side), Bella of Beta
/// (consignee side). Ann is Acme's member and Ben is Beta's.
/// </summary>
[Collection(ClaimPostgresCollection.Name)]
public class CusDecReleasePostgresTests
{
    private const long Ann = AutoCompleteWorld.Ann, Ben = AutoCompleteWorld.Ben;
    private const long Marty = AutoCompleteWorld.Marty, Bella = AutoCompleteWorld.Bella;
    private const string Declarant = MemberClaims.Declarant, Consignee = MemberClaims.Consignee;
    private static readonly DateTimeOffset ClaimedAt = new(ClaimSeed.StatusBase);

    private static MasterMemberService Service(CdnsDbContext db, AutoCompleteWorld w, long masterId) =>
        new(db, new FakeMasterUser(masterId), w.Clock, NullLogger<MasterMemberService>.Instance);

    private static async Task<MemberClaimListDto?> ListAsync(AutoCompleteWorld w, long masterId, long memberId)
    {
        await using var db = w.Open();
        return await Service(db, w, masterId).GetClaimsAsync(memberId);
    }

    private static async Task<ReleaseClaimsResult?> ReleaseAsync(
        AutoCompleteWorld w, long masterId, long memberId, IReadOnlyList<ReleaseClaimItem> items,
        params IInterceptor[] interceptors)
    {
        await using var db = w.Open(interceptors);
        return await Service(db, w, masterId).ReleaseClaimsAsync(memberId, items);
    }

    private static ReleaseClaimItem Item(long id, string side = Declarant) => new(id, side, ClaimedAt);

    private static async Task GiveAnnBetaAsync(AutoCompleteWorld w)
    {
        await using var db = w.Open();
        w.Subscribe(db, 102, Ann, AutoCompleteWorld.Beta, SubscriptionTypeEnum.Consignee, Bella);
    }

    // ── Releasing ─────────────────────────────────────────────────────────────

    [ClaimPostgresFact]
    public async Task Release_puts_the_side_back_to_New_and_another_member_can_acknowledge_it()
    {
        var w = new AutoCompleteWorld();
        await w.AddAsync(1, declarant: Ann, consignee: Ben, change: c =>
            c.DeclarantAutoCompleteBlocked = c.ConsigneeAutoCompleteBlocked = true);

        Assert.Equal(new ReleaseClaimsResult(1, 0), await ReleaseAsync(w, Marty, Ann, [Item(1)]));

        var c = await w.ReadAsync(1);
        Assert.Equal((null, null, false),
            (c.DeclarantClaimedById, c.DeclarantClaimedDateTime, c.DeclarantAutoCompleteBlocked));
        // The other side is not touched.
        Assert.Equal((Ben, ClaimSeed.StatusBase, true),
            (c.ConsigneeClaimedById!.Value, c.ConsigneeClaimedDateTime!.Value, c.ConsigneeAutoCompleteBlocked));

        Assert.Equal(CusDecActionStatus.Ok, await w.AcknowledgeAsync(Marty, 1));
        Assert.Equal(Marty, (await w.ReadAsync(1)).DeclarantClaimedById);
    }

    [ClaimPostgresFact]
    public async Task The_claim_time_of_a_real_acknowledge_survives_the_trip_through_the_browser()
    {
        var w = new AutoCompleteWorld(); // its clock has more digits than PostgreSQL stores
        await w.AddAsync(1);
        Assert.Equal(CusDecActionStatus.Ok, await w.AcknowledgeAsync(Ann, 1));

        var json = JsonSerializer.Serialize(await ListAsync(w, Marty, Ann), JsonSerializerOptions.Web);
        var row = Assert.Single(JsonSerializer.Deserialize<MemberClaimListDto>(json, JsonSerializerOptions.Web)!.Items);

        Assert.Equal(new ReleaseClaimsResult(1, 0),
            await ReleaseAsync(w, Marty, Ann, [new(row.CusDecId, row.Side, row.ClaimedAt)]));
    }

    [ClaimPostgresFact]
    public async Task An_old_page_cannot_release_a_newer_claim()
    {
        var w = new AutoCompleteWorld();
        await w.AddAsync(1, declarant: Ann);
        await ReleaseAsync(w, Marty, Ann, [Item(1)]);
        Assert.Equal(CusDecActionStatus.Ok, await w.AcknowledgeAsync(Ann, 1));

        Assert.Equal(new ReleaseClaimsResult(0, 1), await ReleaseAsync(w, Marty, Ann, [Item(1)]));
        Assert.Equal(Ann, (await w.ReadAsync(1)).DeclarantClaimedById);
        Assert.Single(await w.HistoryAsync(MemberActivityEvent.CusDecReleased));
    }

    [ClaimPostgresFact]
    public async Task A_claim_without_a_claimed_time_is_listed_last_and_can_be_released()
    {
        var w = new AutoCompleteWorld();
        await w.AddAsync(1, declarant: Ann, change: c => c.DeclarantClaimedDateTime = null);
        await w.AddAsync(2, declarant: Ann);

        var items = (await ListAsync(w, Marty, Ann))!.Items;
        Assert.Equal([(2L, (DateTimeOffset?)ClaimedAt), (1L, null)], items.Select(i => (i.CusDecId, i.ClaimedAt)));

        // An empty time matches only a claim without one, so CusDec 2 stays.
        Assert.Equal(new ReleaseClaimsResult(1, 1),
            await ReleaseAsync(w, Marty, Ann, [new(1, Declarant, null), new(2, Declarant, null)]));

        Assert.Null((await w.ReadAsync(1)).DeclarantClaimedById);
        Assert.Equal(Ann, (await w.ReadAsync(2)).DeclarantClaimedById);
        Assert.Equal([("CusDec", "Released", "Declarant side · CusDec CD-1")],
            (await w.ActivityAsync(Marty, Ann)).Where(a => a.Action == "Released"));
    }

    [ClaimPostgresFact]
    public async Task Only_open_claims_of_this_member_for_the_Masters_companies_are_listed_and_released()
    {
        var w = new AutoCompleteWorld();
        await GiveAnnBetaAsync(w);
        await w.AddAsync(1, declarant: Ann);
        await w.AddAsync(2, declarant: Ann, change: c =>
            (c.DeclarantCompletedById, c.DeclarantCompletedDateTime) = (Ann, ClaimSeed.StatusBase));
        await w.AddAsync(3, declarant: Ann, change: c =>
            (c.DeclarantDisclaimedById, c.DeclarantDisclaimedDateTime) = (Ann, ClaimSeed.StatusBase));
        await w.AddAsync(4, declarant: Marty);
        await w.AddAsync(5, consignee: Ann); // for Beta, which is Bella's
        await w.AddAsync(6);

        var list = (await ListAsync(w, Marty, Ann))!;
        Assert.Equal(1, list.TotalCount);
        Assert.Equal(new MemberClaimDto(1, "CD-1", Declarant, "Acme", ClaimedAt, null), Assert.Single(list.Items));
        Assert.Equal(5, Assert.Single((await ListAsync(w, Bella, Ann))!.Items).CusDecId);

        var result = await ReleaseAsync(w, Marty, Ann,
            [Item(1), Item(2), Item(3), Item(4), Item(5, Consignee), Item(5), Item(6), Item(999)]);

        Assert.Equal(new ReleaseClaimsResult(1, 7), result);
        Assert.Equal((Ann, Ann), ((await w.ReadAsync(2)).DeclarantClaimedById!.Value, (await w.ReadAsync(3)).DeclarantClaimedById!.Value));
        Assert.Equal((Marty, Ann), ((await w.ReadAsync(4)).DeclarantClaimedById!.Value, (await w.ReadAsync(5)).ConsigneeClaimedById!.Value));
        Assert.Single(await w.HistoryAsync(MemberActivityEvent.CusDecReleased));
    }

    [ClaimPostgresFact]
    public async Task A_member_whose_subscription_ended_can_be_released_but_not_by_another_companys_Master()
    {
        var w = new AutoCompleteWorld();
        await w.AddAsync(1, declarant: Ann);
        await w.ChangeAsync(async db =>
        {
            var sub = await db.MemberSubscriptions.SingleAsync(s => s.MemberSubscriptionId == AutoCompleteWorld.AnnSub);
            sub.ExpiryDate = AutoCompleteWorld.Now.AddDays(-30);
        });

        Assert.Null(await ListAsync(w, Bella, Ann));
        Assert.Null(await ReleaseAsync(w, Bella, Ann, [Item(1)]));
        Assert.Equal(Ann, (await w.ReadAsync(1)).DeclarantClaimedById);

        Assert.Equal(1, (await ListAsync(w, Marty, Ann))!.TotalCount);
        Assert.Equal(1, (await ReleaseAsync(w, Marty, Ann, [Item(1)]))!.Released);
    }

    [ClaimPostgresFact]
    public async Task Finished_CusDecs_are_labelled_and_can_be_released()
    {
        var w = new AutoCompleteWorld();
        for (var id = 1; id <= 3; id++) await w.AddAsync(id, declarant: Ann);
        await w.StatusAsync(1);
        await w.StatusAsync(2, "Cancelled");

        Assert.Equal(["Exited", "Cancelled", null], (await ListAsync(w, Marty, Ann))!.Items.Select(i => i.Outcome));
        Assert.Equal(new ReleaseClaimsResult(3, 0), await ReleaseAsync(w, Marty, Ann, [Item(1), Item(2), Item(3)]));
    }

    [ClaimPostgresFact]
    public async Task Over_200_the_oldest_are_listed_first_and_the_next_ones_show_after_a_release()
    {
        const int extra = 5;
        var w = new AutoCompleteWorld();
        await w.ChangeAsync(db =>
        {
            for (var id = 1; id <= MemberClaims.MaxRows + extra; id++) // the highest id is the oldest claim
                ClaimSeed.AddCusDec(db, id, AutoCompleteWorld.Acme, AutoCompleteWorld.Beta, declarantClaimedBy: Ann)
                    .DeclarantClaimedDateTime = ClaimSeed.StatusBase.AddMinutes(-id);
            return Task.CompletedTask;
        });

        var first = (await ListAsync(w, Marty, Ann))!;
        Assert.Equal((MemberClaims.MaxRows, MemberClaims.MaxRows + extra), (first.Items.Count, first.TotalCount));
        Assert.Equal(MemberClaims.MaxRows + extra, first.Items[0].CusDecId);

        var result = await ReleaseAsync(w, Marty, Ann,
            first.Items.Select(i => new ReleaseClaimItem(i.CusDecId, i.Side, i.ClaimedAt)).ToList());
        Assert.Equal(new ReleaseClaimsResult(MemberClaims.MaxRows, 0), result);

        var next = (await ListAsync(w, Marty, Ann))!;
        Assert.Equal(extra, next.TotalCount);
        Assert.Equal([5L, 4, 3, 2, 1], next.Items.Select(i => i.CusDecId));
    }

    // ── History and notifications ─────────────────────────────────────────────

    [ClaimPostgresFact]
    public async Task The_release_shows_in_the_activity_of_that_company_only()
    {
        var w = new AutoCompleteWorld();
        await GiveAnnBetaAsync(w);
        await w.AddAsync(1, declarant: Ann, consignee: Ann);
        await ReleaseAsync(w, Marty, Ann, [Item(1)]);
        // A release for company 11 must not match Acme, company 1.
        await w.ChangeAsync(db =>
        {
            db.MemberActivityLogs.Add(new MemberActivityLog
            {
                MemberId = Ann, Activity = nameof(MemberActivityEvent.CusDecReleased), LogDateTime = AutoCompleteWorld.Now,
                ActivityJson = """{"companyId":11,"cusDecId":9,"side":"Declarant","number":"CD-9","releasedById":10,"claimedAt":null}""",
            });
            return Task.CompletedTask;
        });

        Assert.Equal([("CusDec", "Released", "Declarant side · CusDec CD-1 · acknowledged 1 Jun 2026")],
            (await w.ActivityAsync(Marty, Ann)).Where(a => a.Action == "Released"));
        Assert.DoesNotContain(await w.ActivityAsync(Bella, Ann), a => a.Action == "Released");

        await using var db = w.Open();
        var feed = await Service(db, w, Marty).GetActivityAsync(Ann, 1, 100);
        Assert.Equal("Marty Test", feed!.Items.Single(i => i.Action == "Released").Actor);
    }

    [ClaimPostgresFact]
    public async Task The_member_gets_one_notification_per_release()
    {
        var w = new AutoCompleteWorld();
        for (var id = 1; id <= 3; id++) await w.AddAsync(id, declarant: Ann);

        await ReleaseAsync(w, Marty, Ann, [Item(1), Item(2)]);
        await ReleaseAsync(w, Marty, Ann, [Item(3)]);
        await ReleaseAsync(w, Marty, Ann, [Item(3)]); // nothing left, so nothing is sent

        Assert.Equal(
        [
            (Ann, "Acme released 2 CusDecs you had acknowledged. They are back in New, so other members can acknowledge them.", null),
            (Ann, "Acme released CusDec CD-3. It is back in New, so another member can acknowledge it.", 3L),
        ], await w.NotificationsAsync());
    }

    [ClaimPostgresFact]
    public async Task A_failed_history_row_undoes_that_release_and_the_earlier_ones_are_still_notified()
    {
        var w = new AutoCompleteWorld();
        await w.AddAsync(1, declarant: Ann);
        await w.AddAsync(2, declarant: Ann);
        var inserts = 0;
        var failSecond = new BeforeSql(BeforeSql.HistoryInsert,
            _ => ++inserts == 2 ? throw new InvalidOperationException("no history") : Task.CompletedTask, once: false);

        await Assert.ThrowsAnyAsync<Exception>(() => ReleaseAsync(w, Marty, Ann, [Item(1), Item(2)], failSecond));

        Assert.Null((await w.ReadAsync(1)).DeclarantClaimedById);
        Assert.Equal(Ann, (await w.ReadAsync(2)).DeclarantClaimedById);
        Assert.Single(await w.HistoryAsync(MemberActivityEvent.CusDecReleased));
        Assert.Equal(1, Assert.Single(await w.NotificationsAsync()).CusDecId);
    }

    // ── Races ─────────────────────────────────────────────────────────────────

    [ClaimPostgresFact]
    public async Task The_same_release_twice_at_once_gives_one_release_and_one_history_row()
    {
        var w = new AutoCompleteWorld();
        await w.AddAsync(1, declarant: Ann);
        Task<ReleaseClaimsResult?>? second = null;
        var first = await ReleaseAsync(w, Marty, Ann, [Item(1)], new BeforeSql(BeforeSql.HistoryInsert, async _ =>
        {
            second = ReleaseAsync(w, Marty, Ann, [Item(1)]);
            await Task.Delay(400);
            Assert.False(second.IsCompleted); // it is waiting for the row
        }));

        Assert.Equal(new ReleaseClaimsResult(1, 0), first);
        Assert.Equal(new ReleaseClaimsResult(0, 1), await second!);
        Assert.Single(await w.HistoryAsync(MemberActivityEvent.CusDecReleased));
        Assert.Single(await w.NotificationsAsync());
    }

    [ClaimPostgresFact]
    public async Task Complete_just_before_the_release_wins()
    {
        var w = new AutoCompleteWorld();
        await w.AddAsync(1, declarant: Ann);
        await w.StatusAsync(1);

        var result = await ReleaseAsync(w, Marty, Ann, [Item(1)], new BeforeSql(BeforeSql.CusDecUpdate, async _ =>
            Assert.Equal(CusDecActionStatus.Ok, await w.CompleteAsync(Ann, 1))));

        Assert.Equal(new ReleaseClaimsResult(0, 1), result);
        var c = await w.ReadAsync(1);
        Assert.Equal((Ann, Ann), (c.DeclarantClaimedById!.Value, c.DeclarantCompletedById!.Value));
        Assert.Empty(await w.HistoryAsync(MemberActivityEvent.CusDecReleased));
    }

    [ClaimPostgresFact]
    public async Task Complete_during_a_release_finds_nothing_to_complete()
    {
        var w = new AutoCompleteWorld();
        await w.AddAsync(1, declarant: Ann);
        await w.StatusAsync(1);
        Task<CusDecActionStatus>? complete = null;
        await ReleaseAsync(w, Marty, Ann, [Item(1)], new BeforeSql(BeforeSql.HistoryInsert, async _ =>
        {
            complete = w.CompleteAsync(Ann, 1);
            await Task.Delay(400);
            Assert.False(complete.IsCompleted);
        }));

        Assert.NotEqual(CusDecActionStatus.Ok, await complete!);
        var c = await w.ReadAsync(1);
        Assert.Equal((null, null), (c.DeclarantClaimedById, c.DeclarantCompletedById));
    }

    // ── Endpoints ─────────────────────────────────────────────────────────────

    [ClaimPostgresFact]
    public async Task The_endpoints_check_the_items_and_answer_404_outside_the_Masters_scope()
    {
        var w = new AutoCompleteWorld();
        await w.AddAsync(1, declarant: Ann);
        await using var db = w.Open();
        var marty = new MasterMembersController(Service(db, w, Marty));
        var bella = new MasterMembersController(Service(db, w, Bella));

        foreach (var items in new IReadOnlyList<ReleaseClaimItem>?[]
                 {
                     null, [], [new(1, null, ClaimedAt)], [new(1, "Both", ClaimedAt)], [null!],
                     Enumerable.Repeat(Item(1), MemberClaims.MaxRows + 1).ToList(),
                 })
            Assert.IsType<BadRequestObjectResult>(await marty.ReleaseClaims(Ann, new ReleaseClaimsBody(items)));

        Assert.IsType<NotFoundResult>(await bella.GetClaims(Ann));
        Assert.IsType<NotFoundResult>(await bella.ReleaseClaims(Ann, new ReleaseClaimsBody([Item(1)])));
        Assert.Equal(Ann, (await w.ReadAsync(1)).DeclarantClaimedById);

        Assert.IsType<OkObjectResult>(await marty.GetClaims(Ann));
        var ok = Assert.IsType<OkObjectResult>(await marty.ReleaseClaims(Ann, new ReleaseClaimsBody([Item(1)])));
        Assert.Equal(new ReleaseClaimsResult(1, 0), ok.Value);
    }
}
