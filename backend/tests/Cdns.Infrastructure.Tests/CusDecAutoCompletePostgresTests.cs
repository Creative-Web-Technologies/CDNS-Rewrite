using System.Data.Common;
using Cdns.Application.Feature.Cusdec;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Cusdec;
using Cdns.Infrastructure.Services.Members;
using Cdns.Infrastructure.Tests.Activity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cdns.Infrastructure.Tests;

/// <summary>
/// The test data for automatic completion, on PostgreSQL. Ann holds a declarant subscription to
/// Acme and Ben a consignee subscription to Beta. Marty is the Master of Acme, with his own
/// declarant subscription; Bella is the Master of Beta. Every context is opened fresh, like a request.
/// </summary>
internal sealed class AutoCompleteWorld
{
    public const int Acme = 1, Beta = 2;
    public const long Ann = 1, Ben = 2, Marty = 10, Bella = 20;
    public const long AnnSub = 100, BenSub = 200, MartySub = 300;
    public const string Exited = "Totally exited";

    // A tenth of a microsecond more than PostgreSQL can store, to prove that times still match.
    public static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 27, 6, 0, 0, TimeSpan.Zero).AddTicks(1234567);

    private static long _statusId = 10_000;
    private readonly string _connection = ClaimPgDatabase.ConnectionString();

    public IBusinessClock Clock { get; set; } = new FakeBusinessClock(Now);
    public Cdns.Application.Feature.Subscriptions.IMemberSubscriptionKeyService Keys { get; } = FakeKeyServiceFactory.Create();
    public ListLogger Log { get; } = new();

    public AutoCompleteWorld()
    {
        using var db = ClaimPgDatabase.OpenFresh(_connection);
        ClaimSeed.Company(db, Acme, "Acme", "111111111");
        ClaimSeed.Company(db, Beta, "Beta", "222222222");
        Person(db, Ann, "Ann", MemberType.Member);
        Person(db, Ben, "Ben", MemberType.Member);
        Person(db, Marty, "Marty", MemberType.CompanyMasterMember);
        Person(db, Bella, "Bella", MemberType.CompanyMasterMember);
        db.CompanyMemberMappings.Add(new CompanyMemberMapping { CompanyId = Acme, MemberId = Marty });
        db.CompanyMemberMappings.Add(new CompanyMemberMapping { CompanyId = Beta, MemberId = Bella });
        db.SaveChanges();
        Subscribe(db, AnnSub, Ann, Acme, SubscriptionTypeEnum.Declarant, Marty);
        Subscribe(db, BenSub, Ben, Beta, SubscriptionTypeEnum.Consignee, Bella);
        Subscribe(db, MartySub, Marty, Acme, SubscriptionTypeEnum.Declarant, Marty);
    }

    private static void Person(CdnsDbContext db, long id, string name, MemberType type)
    {
        ClaimSeed.Member(db, id, name, "Test", $"{name}@t", type);
        db.MemberUsers.Add(new MemberUser
        {
            MemberId = id, UserName = $"{name}@t", Password = "x", PasswordSalt = "x",
            CreatedDateTime = Now, LastOtpGeneratedDateTime = Now, GlobalIdentity = Guid.NewGuid(),
            UserStatusType = UserStatusType.Active, MemberType = type,
        });
        db.SaveChanges();
    }

    public void Subscribe(CdnsDbContext db, long id, long memberId, int companyId, SubscriptionTypeEnum type, long masterId) =>
        ClaimSeed.Membership(db, Keys, Clock, id, memberId, companyId, (int)type, masterId);

    public CdnsDbContext Open(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<CdnsDbContext>()
            .UseNpgsql(_connection)
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(new UtcDateTimeOffsetInterceptor(), new UtcDateTimeOffsetCommandInterceptor())
            .AddInterceptors(interceptors)
            .Options);

    public async Task ChangeAsync(Func<CdnsDbContext, Task> change)
    {
        await using var db = Open();
        await change(db);
        await db.SaveChangesAsync();
    }

    // ── What the app does ─────────────────────────────────────────────────────

    public CusDecAutoCompleteService Auto(CdnsDbContext db, int batchSize = 200) =>
        new(db, Clock, TestHelpers.AccessService(db, Clock, Keys), ActivityTestDoubles.RealLogger(db), Log)
        {
            BatchSize = batchSize,
        };

    public async Task<CusDecAutoCompleteResult> RunAsync(
        long? onlyMember = null, int batchSize = 200, params IInterceptor[] interceptors)
    {
        await using var db = Open(interceptors);
        return await Auto(db, batchSize).RunAsync(onlyMember);
    }

    public async Task SetAsync(long memberId, bool on, params IInterceptor[] interceptors)
    {
        await using var db = Open(interceptors);
        await Auto(db).SetEnabledAsync(memberId, on);
    }

    private async Task<CusDecActionStatus> ActAsync(
        long memberId, Func<CusDecService, long, Task<CusDecActionResponse>> action, IInterceptor[] interceptors)
    {
        await using var db = Open(interceptors);
        ICurrentUser user = memberId is Marty or Bella ? new FakeMasterUser(memberId) : new FakeCurrentUser(memberId);
        var sub = memberId switch { Ann => AnnSub, Ben => BenSub, _ => MartySub };
        return (await action(ClaimSeed.Service(db, user, Clock, Keys), sub)).Status;
    }

    public Task<CusDecActionStatus> AcknowledgeAsync(long memberId, long id, params IInterceptor[] i) =>
        ActAsync(memberId, (s, sub) => s.AcknowledgeAsync(sub, id), i);
    public Task<CusDecActionStatus> CompleteAsync(long memberId, long id, params IInterceptor[] i) =>
        ActAsync(memberId, (s, sub) => s.CompleteAsync(sub, id), i);
    public Task<CusDecActionStatus> ReopenAsync(long memberId, long id, params IInterceptor[] i) =>
        ActAsync(memberId, (s, sub) => s.ReopenAsync(sub, id), i);

    // ── Data ──────────────────────────────────────────────────────────────────

    /// <summary>A CusDec of Acme (declarant) and Beta (consignee).</summary>
    public Task AddAsync(long id, long? declarant = null, long? consignee = null, Action<CusDec>? change = null) =>
        ChangeAsync(db =>
        {
            var c = ClaimSeed.AddCusDec(db, id, Acme, Beta, declarantClaimedBy: declarant, consigneeClaimedBy: consignee);
            change?.Invoke(c);
            return Task.CompletedTask;
        });

    public Task StatusAsync(long cusDecId, string word = Exited, DateTime? at = null) =>
        ChangeAsync(db =>
        {
            CusDecCurrentStatusTests.Add(db, cusDecId, Interlocked.Increment(ref _statusId), word,
                at ?? ClaimSeed.StatusBase, false);
            return Task.CompletedTask;
        });

    public async Task<CusDec> ReadAsync(long id)
    {
        await using var db = Open();
        return await db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == id);
    }

    public async Task<List<MemberActivityLog>> HistoryAsync(MemberActivityEvent e = MemberActivityEvent.CusDecAutoCompleted)
    {
        await using var db = Open();
        return await db.MemberActivityLogs.AsNoTracking().Where(a => a.Activity == e.ToString())
            .OrderBy(a => a.MemberActivityLogId).ToListAsync();
    }

    public async Task<List<(long MemberId, string Message, long? CusDecId)>> NotificationsAsync()
    {
        await using var db = Open();
        return (await db.MemberNotifications.AsNoTracking().OrderBy(n => n.MemberId).ThenBy(n => n.MemberNotificationId)
            .ToListAsync()).Select(n => (n.MemberId, n.Message!, n.CusDecId)).ToList();
    }

    /// <summary>The CusDec part of a member's activity, as that company's Master sees it.</summary>
    public async Task<List<(string Category, string Action, string? Detail)>> ActivityAsync(long masterId, long memberId)
    {
        await using var db = Open();
        var page = await new MasterMemberService(db, new FakeMasterUser(masterId), Clock, NullLogger<MasterMemberService>.Instance).GetActivityAsync(memberId, 1, 100);
        Assert.Equal(page!.TotalCount, page.Items.Count);
        return page.Items.Select(i => (i.Category, i.Action, i.Detail)).ToList();
    }
}

/// <summary>Runs an action just before each SQL command that contains the given text.</summary>
internal sealed class BeforeSql(string text, Func<DbCommand, Task> action, bool once = true) : DbCommandInterceptor
{
    public const string CusDecUpdate = "UPDATE cus_decs", HistoryInsert = "INSERT INTO member_activity_logs";
    private bool _done;

    private async Task HitAsync(DbCommand command)
    {
        if (_done || !command.CommandText.Contains(text)) return;
        _done = once;
        await action(command);
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData e, InterceptionResult<int> result, CancellationToken ct = default)
    {
        await HitAsync(command);
        return result;
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData e, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
    {
        await HitAsync(command);
        return result;
    }
}

internal sealed class ListLogger : ILogger<CusDecAutoCompleteService>
{
    public List<(LogLevel Level, string Message)> Lines { get; } = [];
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel level) => true;
    public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format)
    {
        lock (Lines) Lines.Add((level, format(state, ex)));
    }
}

[Collection(ClaimPostgresCollection.Name)]
public class CusDecAutoCompletePostgresTests
{
    private const long Ann = AutoCompleteWorld.Ann, Ben = AutoCompleteWorld.Ben,
        Marty = AutoCompleteWorld.Marty, Bella = AutoCompleteWorld.Bella;

    // ── What is completed ─────────────────────────────────────────────────────

    [ClaimPostgresFact]
    public async Task Declarant_side_alone()
    {
        var w = new AutoCompleteWorld();
        await w.SetAsync(Ann, true);
        await w.AddAsync(1, declarant: Ann, consignee: Ben);
        await w.StatusAsync(1);

        Assert.Equal(new CusDecAutoCompleteResult(1, 0), await w.RunAsync());

        var c = await w.ReadAsync(1);
        Assert.Equal((Ann, null), (c.DeclarantCompletedById!.Value, c.ConsigneeCompletedById));
        Assert.Equal(AutoCompleteWorld.Now.UtcDateTime, c.DeclarantCompletedDateTime!.Value, TimeSpan.FromMicroseconds(1));
        Assert.Null(c.ConsigneeCompletedDateTime);
        Assert.False(c.DeclarantAutoCompleteBlocked);

        var history = Assert.Single(await w.HistoryAsync());
        Assert.Equal((Ann, """{"cusDecId":1,"side":"Declarant"}"""), (history.MemberId!.Value, history.ActivityJson));

        Assert.Equal(new CusDecAutoCompleteResult(0, 0), await w.RunAsync()); // nothing left to do
        Assert.Single(await w.HistoryAsync());
    }

    [ClaimPostgresFact]
    public async Task Consignee_side_alone()
    {
        var w = new AutoCompleteWorld();
        await w.SetAsync(Ben, true);
        await w.AddAsync(1, declarant: Ann, consignee: Ben);
        await w.StatusAsync(1, "Cancelled"); // cancelled finishes a CusDec too

        Assert.Equal(new CusDecAutoCompleteResult(1, 0), await w.RunAsync());

        var c = await w.ReadAsync(1);
        Assert.Equal((null, Ben), (c.DeclarantCompletedById, c.ConsigneeCompletedById!.Value));
        Assert.NotNull(c.ConsigneeCompletedDateTime);
        Assert.Null(c.DeclarantCompletedDateTime);
        Assert.Equal("""{"cusDecId":1,"side":"Consignee"}""", Assert.Single(await w.HistoryAsync()).ActivityJson);
    }

    [ClaimPostgresFact]
    public async Task Both_sides_each_for_its_own_member()
    {
        var w = new AutoCompleteWorld();
        await w.SetAsync(Ann, true);
        await w.SetAsync(Ben, true);
        await w.AddAsync(1, declarant: Ann, consignee: Ben);
        await w.StatusAsync(1);

        Assert.Equal(new CusDecAutoCompleteResult(2, 0), await w.RunAsync());

        var c = await w.ReadAsync(1);
        Assert.Equal((Ann, Ben), (c.DeclarantCompletedById!.Value, c.ConsigneeCompletedById!.Value));
        Assert.Equal(new long?[] { Ann, Ben }, (await w.HistoryAsync()).Select(h => h.MemberId).ToArray());
    }

    [ClaimPostgresFact]
    public async Task A_Master_can_use_it_for_their_own_acknowledgements()
    {
        var w = new AutoCompleteWorld();
        await w.SetAsync(Marty, true);
        await w.AddAsync(1, declarant: Marty);
        await w.AddAsync(2, declarant: Ann); // acknowledged by a member of his company: not his
        await w.StatusAsync(1);
        await w.StatusAsync(2);

        Assert.Equal(1, (await w.RunAsync()).Completed);
        Assert.Equal(Marty, (await w.ReadAsync(1)).DeclarantCompletedById);
        Assert.Null((await w.ReadAsync(2)).DeclarantCompletedById);
    }

    [ClaimPostgresFact]
    public async Task Only_member_limits_the_run_to_that_member()
    {
        var w = new AutoCompleteWorld();
        await w.SetAsync(Ann, true);
        await w.SetAsync(Ben, true);
        await w.AddAsync(1, declarant: Ann, consignee: Ben);
        await w.StatusAsync(1);

        Assert.Equal(1, (await w.RunAsync(onlyMember: Ben)).Completed);
        var c = await w.ReadAsync(1);
        Assert.Equal((null, Ben), (c.DeclarantCompletedById, c.ConsigneeCompletedById!.Value));
    }

    // ── What is never completed ───────────────────────────────────────────────

    /// <summary>Each case spoils one condition of an otherwise ready declarant side of Ann's.</summary>
    private static readonly Dictionary<string, Func<CdnsDbContext, Task>> Spoilers = new()
    {
        ["setting off"] = db => db.Members.Where(m => m.MemberId == Ann)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.AutoCompleteEnabledAt, (DateTimeOffset?)null)),
        ["not acknowledged"] = db => db.CusDecs.ExecuteUpdateAsync(s => s
            .SetProperty(c => c.DeclarantClaimedById, (long?)null)),
        ["acknowledged by someone else"] = db => db.CusDecs.ExecuteUpdateAsync(s => s
            .SetProperty(c => c.DeclarantClaimedById, (long?)Marty)),
        ["disclaimed"] = db => db.CusDecs.ExecuteUpdateAsync(s => s
            .SetProperty(c => c.DeclarantDisclaimedById, (long?)Ann)),
        ["already completed"] = db => db.CusDecs.ExecuteUpdateAsync(s => s
            .SetProperty(c => c.DeclarantCompletedById, (long?)Ann)
            .SetProperty(c => c.DeclarantCompletedDateTime, (DateTime?)ClaimSeed.StatusBase)),
        ["blocked"] = db => db.CusDecs.ExecuteUpdateAsync(s => s
            .SetProperty(c => c.DeclarantAutoCompleteBlocked, true)),
        ["no finishing status"] = db => db.CusDecStatuses.ExecuteDeleteAsync(),
        ["only the word Exit"] = db => db.CusDecStatuses.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Exit")),
        ["another company"] = db => db.CusDecs.ExecuteUpdateAsync(s => s
            .SetProperty(c => c.DeclarantCompanyId, (int?)AutoCompleteWorld.Beta)),
        ["subscription for the other side"] = Sub(s => s.SubscriptionTypeEnum = (int)SubscriptionTypeEnum.Consignee),
        ["subscription expired yesterday"] = Sub(s => s.ExpiryDate = new FakeBusinessClock(AutoCompleteWorld.Now).StartOfToday().AddDays(-1)),
        ["subscription deactivated"] = Sub(s => s.MemberSubscriptionStatusEnum = (int)MemberSubscriptionStatusEnum.Deactivate),
        ["subscription suspended"] = Sub(s => s.MemberSubscriptionStatusEnum = (int)MemberSubscriptionStatusEnum.Suspended),
        ["subscription not paid"] = Sub(s => s.MemberSubscriptionStatusEnum = (int)MemberSubscriptionStatusEnum.PaymentPending),
        ["subscription key missing"] = db => db.MemberSubscriptions.ExecuteUpdateAsync(s => s.SetProperty(x => x.Key, (string?)null)),
        ["subscription key wrong"] = db => db.MemberSubscriptions.ExecuteUpdateAsync(s => s.SetProperty(x => x.Key, "d3Jvbmc=")),
        ["company deleted"] = db => db.Companies.ExecuteUpdateAsync(s => s.SetProperty(c => c.IsDeleted, true)),
        ["company not active"] = db => db.Companies.ExecuteUpdateAsync(s => s
            .SetProperty(c => c.CompanyStatusEnum, (int)CompanyStatusEnum.Active + 1)),
        ["account suspended"] = User(UserStatusType.Suspended),
        ["account deactivated"] = User(UserStatusType.Deactivated),
        ["account not active yet"] = User(UserStatusType.NotActive),
        ["account deleted"] = db => db.Members.Where(m => m.MemberId == Ann)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.IsDeleted, true)),
    };

    private static Func<CdnsDbContext, Task> User(UserStatusType status) => db =>
        db.MemberUsers.Where(u => u.MemberId == Ann).ExecuteUpdateAsync(s => s.SetProperty(u => u.UserStatusType, status));

    // Re-signed, so the subscription is refused for the changed value and not for its key.
    private static Func<CdnsDbContext, Task> Sub(Action<MemberSubscription> change) => async db =>
    {
        var sub = await db.MemberSubscriptions.SingleAsync(s => s.MemberSubscriptionId == AutoCompleteWorld.AnnSub);
        change(sub);
        sub.Key = FakeKeyServiceFactory.Create().Generate(sub);
        await db.SaveChangesAsync();
    };

    public static TheoryData<string> SpoilerNames() => new(Spoilers.Keys);

    private static async Task<AutoCompleteWorld> ReadyForAnnAsync()
    {
        var w = new AutoCompleteWorld();
        await w.SetAsync(Ann, true);
        await w.AddAsync(1, declarant: Ann);
        await w.StatusAsync(1);
        return w;
    }

    private static async Task AssertNotCompletedByTheJobAsync(AutoCompleteWorld w, CusDecAutoCompleteResult result)
    {
        Assert.Equal(new CusDecAutoCompleteResult(0, 0), result);
        Assert.Empty(await w.HistoryAsync());
        Assert.Empty(await w.NotificationsAsync());
    }

    [ClaimPostgresTheory]
    [MemberData(nameof(SpoilerNames))]
    public async Task Never_completed(string condition)
    {
        var w = await ReadyForAnnAsync();
        await using (var db = w.Open()) await Spoilers[condition](db);

        await AssertNotCompletedByTheJobAsync(w, await w.RunAsync());
    }

    /// <summary>The same conditions, each changed after the batch was read: the update repeats them all.</summary>
    [ClaimPostgresTheory]
    [MemberData(nameof(SpoilerNames))]
    public async Task Never_completed_when_it_changes_during_the_run(string condition)
    {
        var w = await ReadyForAnnAsync();
        var hit = false;
        var change = new BeforeSql(BeforeSql.CusDecUpdate, async _ =>
        {
            hit = true;
            await using var db = w.Open();
            await Spoilers[condition](db);
        });

        var result = await w.RunAsync(interceptors: change);

        Assert.True(hit);
        await AssertNotCompletedByTheJobAsync(w, result);
    }

    [ClaimPostgresFact]
    public async Task Expired_subscription_is_skipped_and_completed_after_renewal()
    {
        var w = await ReadyForAnnAsync();
        await w.ChangeAsync(Spoilers["subscription expired yesterday"]);
        Assert.Equal(0, (await w.RunAsync()).Completed);

        await w.ChangeAsync(Sub(s => s.ExpiryDate = w.Clock.StartOfToday().AddDays(30)));
        Assert.Equal(1, (await w.RunAsync()).Completed);
        Assert.Equal(Ann, (await w.ReadAsync(1)).DeclarantCompletedById);
    }

    [ClaimPostgresFact]
    public async Task An_expired_subscription_does_not_hide_a_renewed_one()
    {
        var w = await ReadyForAnnAsync();
        await w.ChangeAsync(Spoilers["subscription expired yesterday"]);
        await using (var db = w.Open())
            w.Subscribe(db, 101, Ann, AutoCompleteWorld.Acme, SubscriptionTypeEnum.Declarant, Marty);

        Assert.Equal(1, (await w.RunAsync()).Completed);
    }

    // ── The setting and the blocked marker ────────────────────────────────────

    [ClaimPostgresFact]
    public async Task Turning_it_on_leaves_what_is_already_finished_to_the_member()
    {
        var w = new AutoCompleteWorld();
        await w.AddAsync(1, declarant: Ann, consignee: Ben); // finished before
        await w.AddAsync(2, declarant: Ann, consignee: Ben); // finishes after
        await w.AddAsync(3, declarant: Marty);               // finished, but not Ann's
        await w.StatusAsync(1);
        await w.StatusAsync(3);

        await w.SetAsync(Ann, true);
        await w.StatusAsync(2);

        Assert.Equal(1, (await w.RunAsync()).Completed);
        var before = await w.ReadAsync(1);
        Assert.Equal((true, false), (before.DeclarantAutoCompleteBlocked, before.ConsigneeAutoCompleteBlocked));
        Assert.Null(before.DeclarantCompletedById);
        Assert.Equal(Ann, (await w.ReadAsync(2)).DeclarantCompletedById);
        Assert.False((await w.ReadAsync(3)).DeclarantAutoCompleteBlocked);

        Assert.Equal(CusDecActionStatus.Ok, await w.CompleteAsync(Ann, 1)); // by hand always works
        Assert.Equal(Ann, (await w.ReadAsync(1)).DeclarantCompletedById);
        Assert.Single(await w.HistoryAsync());
    }

    [ClaimPostgresFact]
    public async Task Off_then_on_again_leaves_what_finished_in_between()
    {
        var w = new AutoCompleteWorld();
        await w.AddAsync(1, declarant: Ann);
        await w.AddAsync(2, declarant: Ann);
        await w.SetAsync(Ann, true);
        await w.SetAsync(Ann, false);
        await using (var db = w.Open())
            Assert.Null((await db.Members.SingleAsync(m => m.MemberId == Ann)).AutoCompleteEnabledAt);

        await w.StatusAsync(1);
        Assert.Equal(0, (await w.RunAsync()).Completed);

        await w.SetAsync(Ann, true);
        await w.StatusAsync(2);
        Assert.Equal(1, (await w.RunAsync()).Completed);
        Assert.Null((await w.ReadAsync(1)).DeclarantCompletedById);
        Assert.Equal(Ann, (await w.ReadAsync(2)).DeclarantCompletedById);
    }

    [ClaimPostgresFact]
    public async Task Turning_it_on_twice_changes_nothing_the_second_time()
    {
        var w = await ReadyForAnnAsync(); // on, and one is ready
        w.Clock = new FakeBusinessClock(AutoCompleteWorld.Now.AddHours(1));
        await w.SetAsync(Ann, true);
        await w.SetAsync(Ben, false); // already off

        Assert.Single(await w.HistoryAsync(MemberActivityEvent.AutoCompleteEnabled));
        Assert.Empty(await w.HistoryAsync(MemberActivityEvent.AutoCompleteDisabled));
        Assert.Equal(1, (await w.RunAsync()).Completed); // it was not blocked by the second one

        await w.SetAsync(Ann, false);
        Assert.Equal(Ann, Assert.Single(await w.HistoryAsync(MemberActivityEvent.AutoCompleteDisabled)).MemberId);
    }

    [ClaimPostgresTheory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task Acknowledge_blocks_only_when_on_and_already_finished(bool on, bool finished, bool blocked)
    {
        var w = new AutoCompleteWorld();
        if (on) { await w.SetAsync(Ann, true); await w.SetAsync(Ben, true); }
        await w.AddAsync(1);
        if (finished) await w.StatusAsync(1); else await w.StatusAsync(1, "Exit");

        Assert.Equal(CusDecActionStatus.Ok, await w.AcknowledgeAsync(Ann, 1));
        Assert.Equal(CusDecActionStatus.Ok, await w.AcknowledgeAsync(Ben, 1));
        var c = await w.ReadAsync(1);
        Assert.Equal((blocked, blocked), (c.DeclarantAutoCompleteBlocked, c.ConsigneeAutoCompleteBlocked));

        if (!finished) await w.StatusAsync(1);
        Assert.Equal(on && !blocked ? 2 : 0, (await w.RunAsync()).Completed);
        if (blocked) Assert.Equal(CusDecActionStatus.Ok, await w.CompleteAsync(Ann, 1));
    }

    [ClaimPostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reopen_always_blocks_that_side_only(bool on)
    {
        var w = new AutoCompleteWorld();
        await w.AddAsync(1, declarant: Ann, consignee: Ben);
        await w.SetAsync(Ben, true);
        await w.StatusAsync(1);
        Assert.Equal(CusDecActionStatus.Ok, await w.CompleteAsync(Ann, 1));
        if (on) await w.SetAsync(Ann, true);

        Assert.Equal(CusDecActionStatus.Ok, await w.ReopenAsync(Ann, 1));
        var c = await w.ReadAsync(1);
        Assert.Equal((true, false), (c.DeclarantAutoCompleteBlocked, c.ConsigneeAutoCompleteBlocked));

        if (!on) await w.ChangeAsync(async db => (await db.Members.SingleAsync(m => m.MemberId == Ann)).AutoCompleteEnabledAt = w.Clock.Now());
        Assert.Equal(1, (await w.RunAsync()).Completed); // Ben's side only
        Assert.Null((await w.ReadAsync(1)).DeclarantCompletedById);

        Assert.Equal(CusDecActionStatus.Ok, await w.CompleteAsync(Ann, 1));
    }

    [ClaimPostgresFact]
    public async Task Reopening_one_that_is_not_completed_does_not_block_it()
    {
        var w = await ReadyForAnnAsync();
        Assert.Equal(CusDecActionStatus.Ok, await w.ReopenAsync(Ann, 1));
        Assert.Equal(1, (await w.RunAsync()).Completed);
    }

    // ── Races ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// Stops the first writer inside its transaction, just before its history row, so it holds the
    /// row lock. The second writer has read the same state and now waits for that lock.
    /// </summary>
    [ClaimPostgresFact]
    public async Task Two_runs_at_once_give_one_completion_and_one_history_row()
    {
        var w = await ReadyForAnnAsync();
        Task<CusDecAutoCompleteResult>? second = null;
        var first = await w.RunAsync(interceptors: new BeforeSql(BeforeSql.HistoryInsert, async _ =>
        {
            second = w.RunAsync();
            await Task.Delay(400);
            Assert.False(second.IsCompleted); // it is waiting for the row
        }));

        Assert.Equal(1, first.Completed);
        Assert.Equal(new CusDecAutoCompleteResult(0, 0), await second!);
        Assert.Single(await w.HistoryAsync());
        Assert.Single(await w.NotificationsAsync());
    }

    [ClaimPostgresFact]
    public async Task Complete_waits_for_a_run_and_answers_ok_without_a_second_completion()
    {
        var w = await ReadyForAnnAsync();
        Task<CusDecActionStatus>? manual = null;
        await w.RunAsync(interceptors: new BeforeSql(BeforeSql.HistoryInsert, async _ =>
        {
            w.Clock = new FakeBusinessClock(AutoCompleteWorld.Now.AddMinutes(1));
            manual = w.CompleteAsync(Ann, 1);
            await Task.Delay(400);
            Assert.False(manual.IsCompleted);
        }));

        Assert.Equal(CusDecActionStatus.Ok, await manual!);
        var at = (await w.ReadAsync(1)).DeclarantCompletedDateTime!.Value;
        Assert.Equal(AutoCompleteWorld.Now.UtcDateTime, at, TimeSpan.FromMicroseconds(1)); // the run's time is kept
        Assert.Contains(("CusDec", "Completed automatically", "Declarant side · CusDec CD-1"), await w.ActivityAsync(Marty, Ann));
    }

    [ClaimPostgresFact]
    public async Task A_run_that_read_the_side_before_Complete_and_Reopen_leaves_it_open()
    {
        var w = await ReadyForAnnAsync();
        var result = await w.RunAsync(interceptors: new BeforeSql(BeforeSql.CusDecUpdate, async _ =>
        {
            Assert.Equal(CusDecActionStatus.Ok, await w.CompleteAsync(Ann, 1));
            Assert.Equal(CusDecActionStatus.Ok, await w.ReopenAsync(Ann, 1));
        }));

        await AssertNotCompletedByTheJobAsync(w, result);
        Assert.Null((await w.ReadAsync(1)).DeclarantCompletedById);
    }

    [ClaimPostgresFact]
    public async Task Reopen_after_a_run_stays_open_while_more_runs_start()
    {
        var w = await ReadyForAnnAsync();
        Assert.Equal(1, (await w.RunAsync()).Completed);

        var reopen = w.ReopenAsync(Ann, 1);
        var runs = await Task.WhenAll(w.RunAsync(), w.RunAsync());

        Assert.Equal(CusDecActionStatus.Ok, await reopen);
        Assert.Equal(0, runs.Sum(r => r.Completed));
        var c = await w.ReadAsync(1);
        Assert.Equal((null, true), (c.DeclarantCompletedById, c.DeclarantAutoCompleteBlocked));
    }

    /// <summary>Many CusDecs, with runs, Complete and Reopen all at the same time.</summary>
    [ClaimPostgresFact]
    public async Task Everything_at_once_stays_consistent()
    {
        const int count = 40;
        var w = new AutoCompleteWorld();
        await w.SetAsync(Ann, true);
        await w.ChangeAsync(db =>
        {
            for (var id = 1; id <= count; id++)
            {
                ClaimSeed.AddCusDec(db, id, AutoCompleteWorld.Acme, AutoCompleteWorld.Beta, declarantClaimedBy: Ann);
                CusDecCurrentStatusTests.Add(db, id, id, AutoCompleteWorld.Exited, ClaimSeed.StatusBase, false);
            }
            return Task.CompletedTask;
        });

        var runs = Enumerable.Range(0, 4).Select(_ => w.RunAsync(batchSize: 7)).ToList();
        var byHand = Task.Run(async () =>
        {
            for (var id = 1; id <= count; id += 2)
            {
                Assert.Equal(CusDecActionStatus.Ok, await w.CompleteAsync(Ann, id));
                if (id % 4 == 1) Assert.Equal(CusDecActionStatus.Ok, await w.ReopenAsync(Ann, id));
            }
        });
        await byHand;
        var results = await Task.WhenAll(runs);
        await w.RunAsync();

        var history = await w.HistoryAsync();
        Assert.Equal(history.Count, history.Select(h => h.ActivityJson).Distinct().Count()); // never twice
        Assert.Equal(0, results.Sum(r => r.Failed));
        for (var id = 1; id <= count; id++)
        {
            var c = await w.ReadAsync(id);
            Assert.Equal(id % 4 == 1, c.DeclarantCompletedById is null); // reopened ones stay open
            Assert.Equal(id % 4 == 1, c.DeclarantAutoCompleteBlocked);
        }
    }

    [ClaimPostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Acknowledge_and_turning_it_on_at_the_same_time_never_miss_a_block(bool acknowledgeFirst)
    {
        var w = new AutoCompleteWorld();
        await w.AddAsync(1);
        await w.StatusAsync(1); // already finished, so it must end up blocked either way

        Task? other = null;
        var hold = new BeforeSql(BeforeSql.CusDecUpdate, async _ =>
        {
            other = acknowledgeFirst ? w.SetAsync(Ann, true) : w.AcknowledgeAsync(Ann, 1);
            await Task.Delay(400);
            Assert.False(other.IsCompleted); // it waits for the member's row
        });
        if (acknowledgeFirst) await w.AcknowledgeAsync(Ann, 1, hold); else await w.SetAsync(Ann, true, hold);
        await other!;

        var c = await w.ReadAsync(1);
        Assert.Equal((Ann, true), (c.DeclarantClaimedById!.Value, c.DeclarantAutoCompleteBlocked));
        await AssertNotCompletedByTheJobAsync(w, await w.RunAsync());
    }

    // ── Batches and failures ──────────────────────────────────────────────────

    [ClaimPostgresFact]
    public async Task More_than_one_batch_with_failures_ends_and_completes_the_rest()
    {
        const int count = 11;
        var w = new AutoCompleteWorld();
        await w.SetAsync(Ann, true);
        for (var id = 1; id <= count; id++) { await w.AddAsync(id, declarant: Ann); await w.StatusAsync(id); }

        // The whole first batch fails, and one in a later batch.
        long[] bad = [1, 2, 3, 8];
        var fail = new BeforeSql(BeforeSql.CusDecUpdate, command =>
            command.Parameters.Cast<DbParameter>().Any(p => p.Value is long id && bad.Contains(id) && p.ParameterName.Contains("CusDecId"))
                ? throw new InvalidOperationException("simulated failure")
                : Task.CompletedTask, once: false);

        Assert.Equal(new CusDecAutoCompleteResult(count - bad.Length, bad.Length), await w.RunAsync(batchSize: 3, interceptors: fail));

        var errors = w.Log.Lines.Where(l => l.Level == LogLevel.Error).Select(l => l.Message).ToList();
        Assert.Equal(bad.Length, errors.Count);
        Assert.All(bad, id => Assert.Contains(errors, m => m.Contains($"CusDec {id} ")));
        Assert.Equal((Ann, "7 CusDecs reached a final status, so CDNS completed them for you.", null), Assert.Single(await w.NotificationsAsync()));

        Assert.Equal(new CusDecAutoCompleteResult(bad.Length, 0), await w.RunAsync(batchSize: 3)); // the next run
        Assert.Equal(count, (await w.HistoryAsync()).Count);
    }

    [ClaimPostgresFact]
    public async Task A_batch_of_refused_subscriptions_does_not_stop_the_ones_after_it()
    {
        var w = new AutoCompleteWorld();
        await w.SetAsync(Ann, true);
        await w.SetAsync(Marty, true);
        for (var id = 1; id <= 6; id++) { await w.AddAsync(id, declarant: id <= 4 ? Ann : Marty); await w.StatusAsync(id); }
        await w.ChangeAsync(db => db.MemberSubscriptions.Where(s => s.MemberId == Ann)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Key, "d3Jvbmc=")));

        Assert.Equal(new CusDecAutoCompleteResult(2, 0), await w.RunAsync(batchSize: 2));
        Assert.All(await w.HistoryAsync(), h => Assert.Equal(Marty, h.MemberId));
    }

    [ClaimPostgresFact]
    public async Task Without_its_history_row_a_side_is_not_completed()
    {
        var w = await ReadyForAnnAsync();
        var result = await w.RunAsync(interceptors:
            new BeforeSql(BeforeSql.HistoryInsert, _ => throw new InvalidOperationException("simulated failure")));

        Assert.Equal(new CusDecAutoCompleteResult(0, 1), result);
        Assert.Null((await w.ReadAsync(1)).DeclarantCompletedById);
        Assert.Empty(await w.NotificationsAsync());
    }

    // ── Notifications ─────────────────────────────────────────────────────────

    [ClaimPostgresFact]
    public async Task One_notification_per_member_per_run()
    {
        var w = new AutoCompleteWorld();
        await w.SetAsync(Ann, true);
        await w.SetAsync(Ben, true);
        await w.AddAsync(1, declarant: Ann, consignee: Ben);
        await w.AddAsync(2, declarant: Ann);
        await w.StatusAsync(1);
        await w.StatusAsync(2);

        await w.RunAsync();
        await w.RunAsync(); // nothing new, so no new notification

        Assert.Equal(
        [
            (Ann, "2 CusDecs reached a final status, so CDNS completed them for you.", null),
            (Ben, "CusDec CD-1 reached a final status, so CDNS completed it for you.", 1L),
        ], await w.NotificationsAsync());
    }

    [ClaimPostgresFact]
    public async Task Both_sides_of_one_CusDec_for_one_member_count_as_one_CusDec()
    {
        var w = new AutoCompleteWorld();
        await using (var db = w.Open())
            w.Subscribe(db, 102, Ann, AutoCompleteWorld.Beta, SubscriptionTypeEnum.Consignee, Bella);
        await w.SetAsync(Ann, true);
        await w.AddAsync(1, declarant: Ann, consignee: Ann, change: c => c.CusDecNumber = null);
        await w.StatusAsync(1);

        Assert.Equal(2, (await w.RunAsync()).Completed);
        Assert.Equal((Ann, "CusDec #1 reached a final status, so CDNS completed it for you.", 1L),
            Assert.Single(await w.NotificationsAsync()));
    }

    // ── What a Master sees ────────────────────────────────────────────────────

    [ClaimPostgresFact]
    public async Task A_Master_sees_only_the_automatic_completions_of_their_own_company()
    {
        var w = new AutoCompleteWorld();
        await using (var db = w.Open())
            w.Subscribe(db, 102, Ann, AutoCompleteWorld.Beta, SubscriptionTypeEnum.Consignee, Bella);
        await w.SetAsync(Ann, true);
        await w.AddAsync(1, declarant: Ann);
        await w.AddAsync(2, consignee: Ann);
        await w.StatusAsync(1);
        await w.StatusAsync(2);
        Assert.Equal(2, (await w.RunAsync()).Completed);

        var acme = await w.ActivityAsync(Marty, Ann);
        var beta = await w.ActivityAsync(Bella, Ann);

        Assert.Equal([("CusDec", "Completed automatically", "Declarant side · CusDec CD-1")],
            acme.Where(a => a.Action.StartsWith("Completed")));
        Assert.Equal([("CusDec", "Completed automatically", "Consignee side · CusDec CD-2")],
            beta.Where(a => a.Action.StartsWith("Completed")));
        Assert.DoesNotContain(acme, a => a.Detail?.Contains("CD-2") == true);
        Assert.DoesNotContain(beta, a => a.Detail?.Contains("CD-1") == true);
        // The setting is the only account event: the completion is never listed as one.
        Assert.Equal(["Auto-complete turned on"], acme.Where(a => a.Category == "Account").Select(a => a.Action));
        Assert.Equal(["Auto-complete turned on"], beta.Where(a => a.Category == "Account").Select(a => a.Action));
    }

    [ClaimPostgresFact]
    public async Task Reopened_and_completed_by_hand_reads_as_a_normal_completion()
    {
        var w = await ReadyForAnnAsync();
        await w.RunAsync();
        Assert.Contains(await w.ActivityAsync(Marty, Ann), a => a.Action == "Completed automatically");

        await w.ReopenAsync(Ann, 1);
        Assert.DoesNotContain(await w.ActivityAsync(Marty, Ann), a => a.Action.StartsWith("Completed"));

        w.Clock = new FakeBusinessClock(AutoCompleteWorld.Now.AddSeconds(1));
        await w.CompleteAsync(Ann, 1);
        var activity = await w.ActivityAsync(Marty, Ann);
        Assert.Contains(("CusDec", "Completed", "Declarant side · CusDec CD-1"), activity);
        Assert.DoesNotContain(activity, a => a.Action == "Completed automatically");
    }
}

/// <summary>
/// The run and the Complete button on the same status histories, every case of the outcome rule:
/// each case is on two CusDecs, one for the run and one for the button.
/// </summary>
[Collection(ClaimPostgresCollection.Name)]
public class CusDecAutoCompleteCasesPostgresTests
{
    public static TheoryData<string> CaseNames() => CusDecOutcomeTests.CaseNames();

    [ClaimPostgresTheory]
    [MemberData(nameof(CaseNames))]
    public async Task The_run_agrees_with_the_Complete_button(string name)
    {
        var test = CusDecOutcomeTests.Cases[name];
        var w = new AutoCompleteWorld();
        await w.SetAsync(AutoCompleteWorld.Ann, true);
        await w.ChangeAsync(db =>
        {
            foreach (var (word, office, exit) in test.ExtraRules)
                db.CusDecCompletionRules.Add(new CusDecCompletionRule { StatusValue = word, OfficeCode = office, CountsAsExit = exit });
            foreach (var m in test.Mappings)
                db.CusDecStatusMappings.Add(new CusDecStatusMapping
                {
                    AsycudaStatus = m.AsycudaStatus, AsycudaDescription = m.AsycudaDescription, CdnsStatus = m.CdnsStatus, IsShow = m.IsShow,
                });
            long id = 100;
            foreach (var cusDecId in new long[] { 1, 2 })
            {
                ClaimSeed.AddCusDec(db, cusDecId, declarantClaimedBy: cusDecId == 1 ? AutoCompleteWorld.Ann : AutoCompleteWorld.Marty,
                    office: test.Office);
                foreach (var row in test.Rows)
                    CusDecCurrentStatusTests.Add(db, cusDecId, (row.Id ?? ++id) + 1000 * cusDecId, row.Word,
                        row.Hours is { } h ? ClaimSeed.StatusBase.AddHours(h) : null, row.Inspection);
            }
            return Task.CompletedTask;
        });

        var run = await w.RunAsync();
        var button = await w.CompleteAsync(AutoCompleteWorld.Marty, 2);

        var expected = test.Expected != CusDecOutcome.None;
        Assert.Equal(expected, button == CusDecActionStatus.Ok);
        Assert.Equal(new CusDecAutoCompleteResult(expected ? 1 : 0, 0), run);
        Assert.Equal(expected, (await w.ReadAsync(1)).DeclarantCompletedDateTime is not null);
        Assert.Equal(expected, (await w.ReadAsync(2)).DeclarantCompletedDateTime is not null);
    }
}
