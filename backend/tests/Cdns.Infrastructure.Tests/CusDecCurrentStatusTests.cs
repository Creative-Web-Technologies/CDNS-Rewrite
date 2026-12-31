using System.Data.Common;
using System.Text.RegularExpressions;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Cusdec;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Cdns.Infrastructure.Tests;

/// <summary>
/// One current-status rule for the list, Details and Tracking: newest dated visible row, ties
/// by highest id; an undated row only when no dated row is visible. The rules run in memory;
/// the PostgreSQL class below repeats the comparison and checks how much is read.
/// </summary>
public class CusDecCurrentStatusTests
{
    internal const long MemberId = 1;
    internal const long SubId = 100;
    internal const string Hidden = "HIDDEN";
    internal static readonly DateTimeOffset Now = new(2026, 11, 23, 6, 0, 0, TimeSpan.Zero);
    private static readonly DateTime T = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    internal static (CdnsDbContext Db, CusDecService Service) Seed(CdnsDbContext db)
    {
        var clock = new FakeBusinessClock(Now);
        var keys = FakeKeyServiceFactory.Create();
        ClaimSeed.Company(db, 1, "Acme", "123456789");
        ClaimSeed.Member(db, MemberId, "Mandy", "Member", "m@t", MemberType.Member);
        ClaimSeed.Member(db, 10, "Marty", "Master", "x@t", MemberType.CompanyMasterMember);
        ClaimSeed.Membership(db, keys, clock, SubId, MemberId, 1, (int)SubscriptionTypeEnum.Declarant, 10);
        db.CusDecStatusMappings.Add(new CusDecStatusMapping
        {
            AsycudaStatus = Hidden, AsycudaDescription = Hidden, CdnsStatus = Hidden, IsShow = false,
        });
        db.SaveChanges();
        return (db, ClaimSeed.Service(db, new FakeCurrentUser(MemberId), clock, keys));
    }

    private static (CdnsDbContext Db, CusDecService Service) NewHarness(string name)
    {
        var (db, service) = Seed(TestHelpers.CreateDb(name));
        ClaimSeed.AddCusDec(db, 1, declarantClaimedBy: MemberId);
        return (db, service);
    }

    internal static void Add(
        CdnsDbContext db, long cusDecId, long id, string status, DateTime? at,
        bool inspection = false, string? description = null)
    {
        description ??= status;
        if (inspection)
            db.CusDecInspectStatuses.Add(new CusDecInspectStatus
            {
                CusDecInspectStatusId = id, CusDecId = cusDecId, Status = status, Description = description,
                StatusDateTime = at, LastSyncDateTime = T, TableName = "inspect",
                ExternalSystemNumber = id, CusDecExternalSystemNumber = cusDecId,
            });
        else
            db.CusDecStatuses.Add(new CusDecStatus
            {
                CusDecStatusId = id, CusDecId = cusDecId, Status = status, Description = description,
                StatusDateTime = at, LastSyncDateTime = T, TableName = "normal",
                ExternalSystemNumber = id, CusDecExternalSystemNumber = cusDecId,
            });
    }

    /// <summary>
    /// The list, Details and Tracking give the same status, description and date, and they are
    /// the first Tracking row. Returns that status.
    /// </summary>
    internal static async Task<string?> AssertAllAgreeAsync(CusDecService service, long cusDecId)
    {
        var items = (await service.GetCusDecsAsync(SubId, ClaimSeed.Query(pageSize: 100))).Value!.Items;
        var row = items.Single(i => i.CusDecId == cusDecId);
        var detail = (await service.GetCusDecDetailAsync(SubId, cusDecId)).Value!;
        var tracking = (await service.GetCusDecTimelineAsync(SubId, cusDecId)).Value!;

        var expected = (row.CurrentStatus, row.CurrentDescription, row.LastUpdate);
        Assert.Equal(expected, (detail.CurrentStatus, detail.CurrentDescription, detail.LastUpdate));
        Assert.Equal(expected, (tracking.CurrentStatus, tracking.CurrentDescription, tracking.LastUpdate));
        var first = tracking.Items.FirstOrDefault();
        Assert.Equal(expected, (first?.Status, first?.Description, first?.DateUtc));
        return row.CurrentStatus;
    }

    /// <summary>
    /// Random histories: many hidden rows, equal dates, undated rows, and more rows than the
    /// first and second read. Tracking reads everything, so it is the reference.
    /// </summary>
    internal static async Task AssertRandomHistoriesAgreeAsync(CdnsDbContext db, CusDecService service, int cusDecs)
    {
        var random = new Random(20261227);
        long id = 0;
        for (var c = 1; c <= cusDecs; c++)
        {
            ClaimSeed.AddCusDec(db, c, declarantClaimedBy: MemberId);
            foreach (var inspection in new[] { false, true })
            {
                var count = new[] { 0, 3, 20, 21, 45, 230 }[random.Next(6)];
                var visibleFrom = random.Next(count + 1); // the newest rows are mostly hidden
                for (var i = 0; i < count; i++)
                {
                    var status = i >= visibleFrom && random.Next(4) == 0 ? $"S{random.Next(5)}" : Hidden;
                    DateTime? at = random.Next(15) == 0 ? null : T.AddHours(-(i / 3));
                    Add(db, c, ++id, status, at, inspection);
                }
            }
        }
        await db.SaveChangesAsync();

        for (var c = 1; c <= cusDecs; c++) await AssertAllAgreeAsync(service, c);
    }

    [Fact]
    public async Task Equal_dates_use_the_highest_id()
    {
        var (db, service) = NewHarness(nameof(Equal_dates_use_the_highest_id));
        await using var _ = db;
        Add(db, 1, 5, "Higher id", T);
        Add(db, 1, 4, "Lower id", T, inspection: true);
        Add(db, 1, 9, "Older", T.AddDays(-1));
        await db.SaveChangesAsync();

        Assert.Equal("Higher id", await AssertAllAgreeAsync(service, 1));
    }

    [Fact]
    public async Task Undated_row_is_not_current_while_a_dated_row_is_visible()
    {
        var (db, service) = NewHarness(nameof(Undated_row_is_not_current_while_a_dated_row_is_visible));
        await using var _ = db;
        Add(db, 1, 1, "Dated", T);
        Add(db, 1, 2, "Undated", null);
        await db.SaveChangesAsync();

        Assert.Equal("Dated", await AssertAllAgreeAsync(service, 1));
    }

    [Fact]
    public async Task Highest_undated_row_is_current_when_no_dated_row_is_visible()
    {
        var (db, service) = NewHarness(nameof(Highest_undated_row_is_current_when_no_dated_row_is_visible));
        await using var _ = db;
        Add(db, 1, 1, Hidden, T);
        Add(db, 1, 2, "Undated low", null);
        Add(db, 1, 3, "Undated high", null, inspection: true);
        await db.SaveChangesAsync();

        Assert.Equal("Undated high", await AssertAllAgreeAsync(service, 1));
        Assert.Null((await service.GetCusDecDetailAsync(SubId, 1)).Value!.LastUpdate);
    }

    [Theory]
    [InlineData(35)]  // beyond the first read
    [InlineData(300)] // beyond the second read
    public async Task Visible_row_is_found_behind_many_hidden_rows(int hiddenRows)
    {
        var (db, service) = NewHarness($"{nameof(Visible_row_is_found_behind_many_hidden_rows)}_{hiddenRows}");
        await using var _ = db;
        Add(db, 1, 1, "Registered", T);
        for (var i = 0; i < hiddenRows; i++) Add(db, 1, 10 + i, Hidden, T.AddMinutes(1 + i));
        await db.SaveChangesAsync();

        Assert.Equal("Registered", await AssertAllAgreeAsync(service, 1));
    }

    [Fact]
    public async Task Newer_document_behind_hidden_rows_beats_an_older_inspection()
    {
        // The inspection is visible at once, but the 21st document is newer.
        var (db, service) = NewHarness(nameof(Newer_document_behind_hidden_rows_beats_an_older_inspection));
        await using var _ = db;
        Add(db, 1, 1, "Old inspection", T, inspection: true);
        Add(db, 1, 2, "Newer document", T.AddDays(1));
        for (var i = 0; i < 20; i++) Add(db, 1, 10 + i, Hidden, T.AddDays(2).AddMinutes(i));
        await db.SaveChangesAsync();

        Assert.Equal("Newer document", await AssertAllAgreeAsync(service, 1));
    }

    [Fact]
    public async Task No_visible_row_gives_no_status()
    {
        var (db, service) = NewHarness(nameof(No_visible_row_gives_no_status));
        await using var _ = db;
        Add(db, 1, 1, Hidden, T);
        await db.SaveChangesAsync();

        Assert.Null(await AssertAllAgreeAsync(service, 1));
    }

    [Fact]
    public async Task Description_is_sent_with_its_own_label()
    {
        var (db, service) = NewHarness(nameof(Description_is_sent_with_its_own_label));
        await using var _ = db;
        db.CusDecStatusMappings.Add(new CusDecStatusMapping
        {
            AsycudaStatus = "Appraised", AsycudaDescription = "CusDec Appraised",
            CdnsStatus = "", CdnsDescription = "Checked by Customs", IsShow = true,
        });
        Add(db, 1, 1, "Appraised", T, inspection: true, description: "CusDec Appraised");
        await db.SaveChangesAsync();

        Assert.Equal("Appraised", await AssertAllAgreeAsync(service, 1));
        var row = Assert.Single((await service.GetCusDecTimelineAsync(SubId, 1)).Value!.Items);
        Assert.Equal(("Appraised", "Checked by Customs", "inspection"), (row.Status, row.Description, row.Kind));
    }

    [Fact]
    public async Task Random_histories_agree()
    {
        var (db, service) = Seed(TestHelpers.CreateDb(nameof(Random_histories_agree)));
        await using var _ = db;
        await AssertRandomHistoriesAgreeAsync(db, service, cusDecs: 40);
    }
}

/// <summary>The same rule on PostgreSQL, and how many rows the list reads.</summary>
[Collection(ClaimPostgresCollection.Name)]
public class CusDecCurrentStatusPostgresTests
{
    /// <summary>
    /// Keeps the row limit of every current-status read. The exited and cancelled query also
    /// sorts status rows, but it starts from cus_decs and returns one row per CusDec.
    /// </summary>
    private sealed class StatusReads : DbCommandInterceptor
    {
        public List<string> Limits { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            var sql = command.CommandText;
            if (Regex.IsMatch(sql, "FROM cus_dec_(inspect_)?statuses") && sql.Contains("ORDER BY")
                && !sql.Contains("FROM cus_decs"))
            {
                var limit = Regex.Match(sql, @"LIMIT @(\w+)");
                Limits.Add(limit.Success ? $"{command.Parameters[limit.Groups[1].Value].Value}" : "all");
            }
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    [ClaimPostgresFact]
    public async Task Random_histories_agree()
    {
        var (db, service) = CusDecCurrentStatusTests.Seed(ClaimPgDatabase.OpenFresh(ClaimPgDatabase.ConnectionString()));
        await using var _ = db;
        await CusDecCurrentStatusTests.AssertRandomHistoriesAgreeAsync(db, service, cusDecs: 40);
    }

    [ClaimPostgresFact]
    public async Task List_reads_past_20_rows_only_for_the_CusDec_whose_rows_were_all_hidden()
    {
        var t = ClaimSeed.StatusBase;
        var cs = ClaimPgDatabase.ConnectionString();
        var (db, _) = CusDecCurrentStatusTests.Seed(ClaimPgDatabase.OpenFresh(cs));
        await using var __ = db;
        long id = 0;
        for (var c = 1; c <= 3; c++)
        {
            ClaimSeed.AddCusDec(db, c, declarantClaimedBy: CusDecCurrentStatusTests.MemberId);
            // CusDecs 1 and 2: 60 visible rows. CusDec 3: 1 visible row behind 35 hidden ones.
            for (var i = 0; i < (c < 3 ? 60 : 1); i++)
                CusDecCurrentStatusTests.Add(db, c, ++id, "Registered", t.AddMinutes(i));
        }
        for (var i = 0; i < 35; i++)
            CusDecCurrentStatusTests.Add(db, 3, ++id, CusDecCurrentStatusTests.Hidden, t.AddDays(1).AddMinutes(i));
        await db.SaveChangesAsync();

        var reads = new StatusReads();
        await using var counted = new CdnsDbContext(new DbContextOptionsBuilder<CdnsDbContext>()
            .UseNpgsql(cs).UseSnakeCaseNamingConvention()
            .AddInterceptors(new UtcDateTimeOffsetInterceptor(), new UtcDateTimeOffsetCommandInterceptor(), reads)
            .Options);
        var service = ClaimSeed.Service(counted, new FakeCurrentUser(CusDecCurrentStatusTests.MemberId),
            new FakeBusinessClock(CusDecCurrentStatusTests.Now), FakeKeyServiceFactory.Create());

        var list = (await service.GetCusDecsAsync(CusDecCurrentStatusTests.SubId, ClaimSeed.Query())).Value!;

        Assert.All(list.Items, i => Assert.Equal("Registered", i.CurrentStatus));
        Assert.Equal(3, list.Items.Count);
        // 20 rows from both tables for all three, and one read of 200 for CusDec 3's documents.
        Assert.Equal(6, reads.Limits.Count(l => l == "20"));
        Assert.Equal(["200"], reads.Limits.Where(l => l != "20"));
    }
}
