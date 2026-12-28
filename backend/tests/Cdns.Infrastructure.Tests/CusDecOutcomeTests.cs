using System.Data.Common;
using Cdns.Application.Feature.Cusdec;
using Cdns.Application.Feature.Dashboard;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Cusdec;
using Cdns.Infrastructure.Services.Dashboard;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Cdns.Infrastructure.Tests;

/// <summary>
/// One rule for exited and cancelled: the newest finishing row wins. Every case is checked
/// everywhere the rule is used (list, Details, Tracking, both status cards, both sets of
/// counts, both clearance cards and the Complete check), first in progress and then completed.
/// It runs in memory here and on PostgreSQL in <see cref="CusDecOutcomePostgresTests"/>.
/// </summary>
public class CusDecOutcomeTests
{
    internal const long MemberId = 1;
    internal const long MasterId = 10;
    internal const long SubId = 100;
    private const string Tin = "123456789";
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 6, 0, 0, TimeSpan.Zero);
    private static readonly DateTime Registered = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>A status row. Hours are counted from registration; null means undated.</summary>
    internal sealed record Row(string Word, double? Hours, bool Inspection = false, long? Id = null);

    internal sealed record Case(CusDecOutcome Expected, double? ClearanceHours, params Row[] Rows)
    {
        public string? Office { get; init; } = "COL";
        public (string Word, string Office, bool Exit)[] ExtraRules { get; init; } = [];
        public CusDecStatusMapping[] Mappings { get; init; } = [];
    }

    private const CusDecOutcome None = CusDecOutcome.None;
    private const CusDecOutcome Exited = CusDecOutcome.Exited;
    private const CusDecOutcome Cancelled = CusDecOutcome.Cancelled;

    private static CusDecStatusMapping Map(string word, string label, bool show) =>
        new() { AsycudaStatus = word, AsycudaDescription = word, CdnsStatus = label, IsShow = show };

    internal static readonly Dictionary<string, Case> Cases = new()
    {
        ["cancelled then exited"] = new(Exited, 9, new("Cancelled", 5), new("Totally exited", 9)),
        ["exited then cancelled"] = new(Cancelled, null, new("Totally exited", 5), new("Cancelled", 9)),
        ["exited, cancelled, exited: time runs to the first exit"] =
            new(Exited, 5, new("Totally exited", 5), new("Cancelled", 9), new("Totally exited", 12)),
        ["exited, then a later ordinary row"] =
            new(Exited, 5, new("Totally exited", 5), new("Released", 9)),
        ["cancelled, then a later ordinary row"] =
            new(Cancelled, null, new("Cancelled", 5), new("Released", 9)),
        ["Exit alone"] = new(None, null, new Row("Exit", 5)),
        ["Exit after a cancellation"] = new(Cancelled, null, new("Cancelled", 5), new("Exit", 9)),
        ["words that only look like a finish"] = new(None, null,
            new("Partially exited", 5), new("Totally exited - reversed", 6), new("7001", 7), new("", 8)),
        ["no rows"] = new(None, null),
        ["no containers"] = new(Exited, 5, new Row("Totally exited", 5)),
        ["capitals and outer spaces, exited"] = new(Exited, 5, new Row("  totally EXITED ", 5)),
        ["capitals and outer spaces, cancelled"] = new(Cancelled, null, new Row(" CANCELLED  ", 5)),
        ["number rules"] = new(Cancelled, null, new("700", 5), new("900", 9)),
        ["inspection table, exited last"] =
            new(Exited, 9, new("Cancelled", 5), new("Totally exited", 9, Inspection: true)),
        ["inspection table, cancelled last"] =
            new(Cancelled, null, new("Totally exited", 5), new("Cancelled", 9, Inspection: true)),

        ["undated exit alone"] = new(Exited, null, new Row("Totally exited", null)),
        ["undated: highest id wins, exited"] =
            new(Exited, null, new("Cancelled", null, Id: 1), new("Totally exited", null, Id: 2)),
        ["undated: highest id wins, cancelled"] =
            new(Cancelled, null, new("Totally exited", null, Id: 1), new("Cancelled", null, Id: 2)),
        ["a dated row beats an undated one"] =
            new(Exited, 5, new("Totally exited", 5, Id: 1), new("Cancelled", null, Id: 2)),
        ["same time: highest id wins, exited"] =
            new(Exited, 5, new("Cancelled", 5, Id: 1), new("Totally exited", 5, Inspection: true, Id: 2)),
        ["same time: highest id wins, cancelled"] =
            new(Cancelled, null, new("Totally exited", 5, Id: 1), new("Cancelled", 5, Inspection: true, Id: 2)),
        ["same time and id: the document wins"] =
            new(Exited, 5, new("Totally exited", 5, Id: 7), new("Cancelled", 5, Inspection: true, Id: 7)),

        ["hidden exit counts"] = new(Exited, 9, new("Cancelled", 5), new("Totally exited", 9))
            { Mappings = [Map("Totally exited", "Totally exited", show: false)] },
        ["hidden cancellation counts"] = new(Cancelled, null, new("Totally exited", 5), new("Cancelled", 9))
            { Mappings = [Map("Cancelled", "Cancelled", show: false)] },
        ["a mapped label does not count"] = new(None, null, new("Held", 5), new("Gone", 6))
            { Mappings = [Map("Held", "Cancelled", show: true), Map("Gone", "Totally exited", show: true)] },

        ["a new rule applies at once"] = new(Exited, 5, new Row("Left port", 5))
            { ExtraRules = [("Left port", "", true)] },
        ["office rule, its own office"] = new(Exited, 5, new Row("EX", 5))
            { Office = " col ", ExtraRules = [("EX", "COL", true)] },
        ["office rule, another office"] = new(None, null, new Row("EX", 5))
            { Office = "KTM", ExtraRules = [("EX", "COL", true)] },
        ["office rule, no office"] = new(None, null, new Row("EX", 5))
            { Office = null, ExtraRules = [("EX", "COL", true)] },
        ["an office rule can turn off an exit"] = new(Cancelled, null, new Row("Totally exited", 5))
            { ExtraRules = [("Totally exited", "COL", false)] },
        ["an empty rule matches nothing"] = new(None, null, new("", 5), new("  ", 6))
            { ExtraRules = [(" ", "", true)] },
    };

    public static TheoryData<string> CaseNames() => new(Cases.Keys);

    [Theory]
    [MemberData(nameof(CaseNames))]
    public async Task Same_answer_everywhere(string name)
    {
        await using var db = TestHelpers.CreateDb($"outcome-{Guid.NewGuid()}");
        await AssertCaseAsync(db, Cases[name]);
    }

    [Fact]
    public async Task Random_histories_match_a_plain_reading_of_the_rule()
    {
        await using var db = TestHelpers.CreateDb($"outcome-{Guid.NewGuid()}");
        await AssertRandomHistoriesAsync(db, cusDecs: 150);
    }

    // ── Shared with PostgreSQL ───────────────────────────────────────────────

    internal static void Seed(CdnsDbContext db)
    {
        var clock = new FakeBusinessClock(Now);
        ClaimSeed.Company(db, 1, "Acme", Tin);
        ClaimSeed.Member(db, MemberId, "Mandy", "Member", "m@t", MemberType.Member);
        ClaimSeed.Member(db, MasterId, "Marty", "Master", "x@t", MemberType.CompanyMasterMember);
        ClaimSeed.Membership(db, FakeKeyServiceFactory.Create(), clock, SubId, MemberId, 1,
            (int)SubscriptionTypeEnum.Declarant, MasterId);
        db.CompanyMemberMappings.Add(new CompanyMemberMapping { CompanyId = 1, MemberId = MasterId });
        db.SaveChanges();
    }

    internal static CusDec AddCusDec(CdnsDbContext db, long id, string? office = "COL")
    {
        var c = ClaimSeed.AddCusDec(db, id, declarantClaimedBy: MemberId, office: office);
        c.DeclarantTinNumber = Tin;
        c.RegistrationDate = Registered;
        return c;
    }

    private static void AddRow(CdnsDbContext db, long cusDecId, long id, Row row) =>
        CusDecCurrentStatusTests.Add(db, cusDecId, id, row.Word,
            row.Hours is { } h ? Registered.AddHours(h) : null, row.Inspection);

    internal static async Task<(MemberDashboardSummary Member, CompanyDashboardSummary Master)> DashboardsAsync(
        CdnsDbContext db)
    {
        var clock = new FakeBusinessClock(Now);
        var access = TestHelpers.AccessService(db, clock, FakeKeyServiceFactory.Create());
        return (
            await new MemberDashboardService(db, new FakeCurrentUser(MemberId), clock, access).GetSummaryAsync(),
            await new CompanyDashboardService(db, new FakeMasterUser(MasterId), clock, access).GetSummaryAsync());
    }

    internal static async Task AssertCaseAsync(CdnsDbContext db, Case test)
    {
        Seed(db);
        foreach (var (word, office, exit) in test.ExtraRules)
            db.CusDecCompletionRules.Add(new CusDecCompletionRule
                { StatusValue = word, OfficeCode = office, CountsAsExit = exit });
        db.CusDecStatusMappings.AddRange(test.Mappings.Select(m => Map(m.AsycudaStatus!, m.CdnsStatus!, m.IsShow)));

        var cusDec = AddCusDec(db, 1, test.Office);
        Assert.Equal(0, cusDec.NoOfContainers);
        long id = 100;
        foreach (var row in test.Rows) AddRow(db, 1, row.Id ?? ++id, row);
        await db.SaveChangesAsync();

        var service = ClaimSeed.Service(db, new FakeCurrentUser(MemberId), new FakeBusinessClock(Now),
            FakeKeyServiceFactory.Create());

        await AssertEverywhereAsync(db, service, test, completed: false);

        // The Complete rule is unchanged: any finishing row allows it. It is a conditional update,
        // which the InMemory provider does not support, so there the columns are set instead.
        if (db.Database.IsRelational())
        {
            var complete = await service.CompleteAsync(SubId, 1);
            Assert.Equal(test.Expected == None ? CusDecActionStatus.NotReadyToComplete : CusDecActionStatus.Ok,
                complete.Status);
            if (test.Expected == None) return;
            Assert.Equal(test.Expected == Cancelled, complete.Item!.IsCancelled);
            db.ChangeTracker.Clear(); // the next read is a new request
        }
        else
        {
            if (test.Expected == None) return;
            (cusDec.DeclarantCompletedById, cusDec.DeclarantCompletedDateTime) = (MemberId, Now.UtcDateTime);
            await db.SaveChangesAsync();
        }

        await AssertEverywhereAsync(db, service, test, completed: true);
    }

    private static async Task AssertEverywhereAsync(
        CdnsDbContext db, CusDecService service, Case test, bool completed)
    {
        var exited = test.Expected == Exited;
        var cancelled = test.Expected == Cancelled;

        // List, Details and Tracking. The Exited badge is only for a CusDec in progress.
        var flags = (exited && !completed, cancelled);
        var item = Assert.Single((await service.GetCusDecsAsync(
            SubId, ClaimSeed.Query(completed ? "completed" : "tracking"))).Value!.Items);
        var detail = (await service.GetCusDecDetailAsync(SubId, 1)).Value!;
        var tracking = (await service.GetCusDecTimelineAsync(SubId, 1)).Value!;
        Assert.Equal(flags, (item.IsExited, item.IsCancelled));
        Assert.Equal(flags, (detail.IsExited, detail.IsCancelled));
        Assert.Equal(flags, (tracking.IsExited, tracking.IsCancelled));
        Assert.Equal(!completed && test.Expected != None, item.CanComplete);
        Assert.Equal(!completed && test.Expected != None, tracking.CanComplete);

        // Both dashboards: the status card and the exited/cancelled counts.
        var (member, master) = await DashboardsAsync(db);
        var (open, done, gone) = cancelled ? (0, 0, 1) : completed ? (0, 1, 0) : (1, 0, 0);
        Assert.Equal(new DeclarationStatusCounts(InProgress: open, Completed: done, Cancelled: gone),
            member.DeclarationStatus);
        Assert.Equal(new MasterDeclarationStatusCounts(Cancelled: gone, InProgress: open, NotYetClaimed: 0, Completed: done),
            master.DeclarationStatus);
        var counts = new CusDecCounts(1, test.Expected == None ? 1 : 0, exited ? 1 : 0, cancelled ? 1 : 0);
        Assert.Equal(counts, member.CusDecs);
        Assert.Equal(counts, master.CusDecs);

        // Clearance time. The Master card counts completed CusDecs only, as before.
        var time = test.ClearanceHours is { } h
            ? new MemberClearanceSummary(h, h, 1) : new MemberClearanceSummary(null, 0, 0);
        Assert.Equal(time, member.Clearances);
        Assert.Equal(completed ? time : new MemberClearanceSummary(null, 0, 0), master.Clearances);
    }

    /// <summary>
    /// Many CusDecs at once, against the rule written as plain C#: newest finishing row by
    /// date, id, document first; and the time from registration to the first dated exit.
    /// </summary>
    internal static async Task AssertRandomHistoriesAsync(CdnsDbContext db, int cusDecs)
    {
        Seed(db);
        db.CusDecCompletionRules.Add(new CusDecCompletionRule
            { StatusValue = "Totally exited", OfficeCode = "KTM", CountsAsExit = false });
        db.CusDecCompletionRules.Add(new CusDecCompletionRule
            { StatusValue = "Left port", OfficeCode = "COL", CountsAsExit = true });

        string[] words = ["Totally exited", " totally EXITED ", "Cancelled", "CANCELLED", "Left port",
            "Registered", "Released", "Exit", "Partially exited"];
        string?[] offices = ["COL", "KTM", " ktm ", null];
        var random = new Random(20261227);
        var expected = new Dictionary<long, CusDecOutcome>();
        var hours = new List<double>();
        long id = 0;

        for (var c = 1L; c <= cusDecs; c++)
        {
            var office = offices[random.Next(offices.Length)];
            AddCusDec(db, c, office);
            var rows = Enumerable.Range(0, random.Next(8))
                .Select(_ => new Row(words[random.Next(words.Length)],
                    random.Next(5) == 0 ? null : random.Next(-1, 6), random.Next(2) == 0, ++id))
                .ToList();
            foreach (var row in rows) AddRow(db, c, row.Id!.Value, row);

            var officeKey = office?.Trim().ToUpperInvariant();
            bool? Exits(Row r) => r.Word.Trim().ToLowerInvariant() switch
            {
                "totally exited" => officeKey != "KTM",
                "left port" when officeKey == "COL" => true,
                "cancelled" => false,
                _ => null,
            };
            var newest = rows.Where(r => Exits(r) is not null)
                .OrderBy(r => r.Hours is null).ThenByDescending(r => r.Hours).ThenByDescending(r => r.Id)
                .FirstOrDefault();
            expected[c] = newest is null ? None : Exits(newest)!.Value ? Exited : Cancelled;
            var first = rows.Where(r => Exits(r) == true && r.Hours is not null).Min(r => r.Hours);
            if (expected[c] == Exited && first >= 0) hours.Add(first.Value);
        }
        await db.SaveChangesAsync();

        Assert.Equal(expected, await CusDecOutcomes.LoadAsync(db, expected.Keys, default));

        var (exited, cancelled) = (expected.Values.Count(o => o == Exited), expected.Values.Count(o => o == Cancelled));
        Assert.True(exited > 10 && cancelled > 10 && hours.Count > 10);
        var (member, master) = await DashboardsAsync(db);
        var counts = new CusDecCounts(cusDecs, cusDecs - exited - cancelled, exited, cancelled);
        Assert.Equal(counts, member.CusDecs);
        Assert.Equal(counts, master.CusDecs);
        Assert.Equal(new DeclarationStatusCounts(cusDecs - cancelled, 0, cancelled), member.DeclarationStatus);
        Assert.Equal(new MasterDeclarationStatusCounts(cancelled, cusDecs - cancelled, 0, 0), master.DeclarationStatus);
        Assert.Equal(MemberClearances.Summarise(hours.Count, hours.Sum()), member.Clearances);
    }
}

/// <summary>The same rule on PostgreSQL, and proof that the dashboards count in the database.</summary>
[Collection(ClaimPostgresCollection.Name)]
public class CusDecOutcomePostgresTests
{
    /// <summary>
    /// Read calls made by every query on a CusDec status table: one per row sent back, and one
    /// more that finds the end.
    /// </summary>
    private sealed class StatusReadCalls : DbCommandInterceptor
    {
        public List<int> Calls { get; } = [];

        public override ValueTask<InterceptionResult> DataReaderClosingAsync(
            DbCommand command, DataReaderClosingEventData eventData, InterceptionResult result)
        {
            if (command.CommandText.Contains("cus_dec_statuses")) Calls.Add(eventData.ReadCount);
            return base.DataReaderClosingAsync(command, eventData, result);
        }
    }

    public static TheoryData<string> CaseNames() => CusDecOutcomeTests.CaseNames();

    [ClaimPostgresTheory]
    [MemberData(nameof(CaseNames))]
    public async Task Same_answer_everywhere(string name)
    {
        await using var db = ClaimPgDatabase.OpenFresh(ClaimPgDatabase.ConnectionString());
        await CusDecOutcomeTests.AssertCaseAsync(db, CusDecOutcomeTests.Cases[name]);
    }

    [ClaimPostgresFact]
    public async Task Random_histories_match_a_plain_reading_of_the_rule()
    {
        await using var db = ClaimPgDatabase.OpenFresh(ClaimPgDatabase.ConnectionString());
        await CusDecOutcomeTests.AssertRandomHistoriesAsync(db, cusDecs: 150);
    }

    [ClaimPostgresFact]
    public async Task Dashboards_never_load_a_row_per_CusDec()
    {
        var cs = ClaimPgDatabase.ConnectionString();
        await using (var db = ClaimPgDatabase.OpenFresh(cs))
            await CusDecOutcomeTests.AssertRandomHistoriesAsync(db, cusDecs: 150);

        var read = new StatusReadCalls();
        await using var counted = new CdnsDbContext(new DbContextOptionsBuilder<CdnsDbContext>()
            .UseNpgsql(cs).UseSnakeCaseNamingConvention()
            .AddInterceptors(new UtcDateTimeOffsetInterceptor(), new UtcDateTimeOffsetCommandInterceptor(), read)
            .Options);
        await CusDecOutcomeTests.DashboardsAsync(counted);

        // On each dashboard: the counts (at most three rows), the status card (one row) and
        // clearance time (one row).
        Assert.Equal(6, read.Calls.Count);
        Assert.All(read.Calls, calls => Assert.InRange(calls, 1, 4));
    }
}
