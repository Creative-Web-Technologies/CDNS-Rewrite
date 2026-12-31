using System.Runtime.CompilerServices;
using Cdns.Application.DTOs.Sync;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.SystemInfrastructureAuditing;
using Cdns.Infrastructure.Persistence;
using Cdns.Worker.Modes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Xunit;

namespace Cdns.Infrastructure.Tests.Sync;

/// <summary>
/// The --backfill mode against a real Postgres (cdns_test), with a fake Oracle service.
/// Every test cleans up its own rows and restores the main worker's row as it found it.
/// </summary>
public class BackfillRunnerTests : IAsyncLifetime
{
    private static readonly string TestConnectionString =
        Environment.GetEnvironmentVariable("CDNS_TEST_CONNECTION")
        ?? "Host=localhost;Port=5432;Database=cdns_test;Username=postgres;Password=postgres";

    // Must match Worker's row; the backfill must never touch it.
    private static readonly Guid MainWorkerAppId = new("3f2a9c1e-6b7d-4e3a-9f0a-5d8c4b1e2a77");

    // One fake CusDec per chunk, in a range no other test uses.
    private const long FirstTestExternalId = 777777901L;
    private static readonly long[] TestExternalIds = { 777777901L, 777777902L, 777777903L };

    // For the --limit-cusdecs tests.
    private static readonly long[] LimitTestIds = { 888800001L, 888800002L, 888800003L };

    private static readonly DateOnly From = new(2026, 1, 1);
    private static readonly DateOnly To = new(2026, 1, 4); // three 24 h chunks
    private static readonly DateTime FromUtc = new(2025, 12, 31, 18, 30, 0, DateTimeKind.Utc); // 2026-01-01 00:00 Colombo
    private static readonly DateTime ToUtc = new(2026, 1, 3, 18, 30, 0, DateTimeKind.Utc);     // 2026-01-04 00:00 Colombo

    private TaskScheduleAppDetail? _mainRowBefore;
    private bool _insertedMainSentinel;

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Cdns.Infrastructure.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    /// <summary>
    /// Returns one CusDec per chunk (chunk index from the window start) and nothing for the
    /// other steps. <see cref="SkipInChunk"/> makes that chunk report skipped rows.
    /// </summary>
    private sealed class FakeAsycudaSyncService : IAsycudaSyncService
    {
        public int? SkipInChunk { get; init; }
        public List<SyncWindow> CusDecWindows { get; } = new();
        public int PaymentSummaryReads;

        public Task<SyncExtract<CusDecSyncRow>> GetChangedCusDecsAsync(SyncWindow window, CancellationToken cancellationToken)
        {
            CusDecWindows.Add(window);
            var chunk = (int)((window.StartUtc - FromUtc).TotalHours / 24);
            var row = new CusDecSyncRow
            {
                CusDecExternalSystemNumber = FirstTestExternalId + chunk,
                CusDecNumber = $"BACKFILL-{chunk}",
                CusDecType = "IM",
                GlobalIdentity = Guid.NewGuid(),
            };

            return Task.FromResult(chunk == SkipInChunk
                ? new SyncExtract<CusDecSyncRow>(new[] { row }, 2, new[] { "123456", "654321" })
                : SyncExtract<CusDecSyncRow>.Clean(new[] { row }));
        }

        public Task<SyncExtract<CusDecItemSyncRow>> GetChangedCusDecItemsAsync(SyncWindow w, CancellationToken c) => Task.FromResult(SyncExtract<CusDecItemSyncRow>.Empty);
        public Task<SyncExtract<CusDecContainerSyncRow>> GetChangedCusDecContainersAsync(SyncWindow w, CancellationToken c) => Task.FromResult(SyncExtract<CusDecContainerSyncRow>.Empty);
        public Task<SyncExtract<CusDecContainerSyncRow>> GetChangedDispatchCusDecContainersAsync(SyncWindow w, CancellationToken c) => Task.FromResult(SyncExtract<CusDecContainerSyncRow>.Empty);
        public Task<SyncExtract<CusDecContainerStatusSyncRow>> GetChangedCusDecContainerStatusesAsync(SyncWindow w, CancellationToken c) => Task.FromResult(SyncExtract<CusDecContainerStatusSyncRow>.Empty);
        public Task<SyncExtract<CusDecStatusSyncRow>> GetChangedCusDecStatusesAsync(SyncWindow w, CancellationToken c) => Task.FromResult(SyncExtract<CusDecStatusSyncRow>.Empty);
        public Task<SyncExtract<CusDecStatusSyncRow>> GetChangedCusDecExitNotesAsync(SyncWindow w, CancellationToken c) => Task.FromResult(SyncExtract<CusDecStatusSyncRow>.Empty);
        public Task<SyncExtract<CusDecInspectStatusSyncRow>> GetChangedCusDecInspectStatusesAsync(SyncWindow w, CancellationToken c) => Task.FromResult(SyncExtract<CusDecInspectStatusSyncRow>.Empty);
        public Task<SyncExtract<CusDecTaxSyncRow>> GetChangedCusDecTaxesAsync(SyncWindow w, CancellationToken c) => Task.FromResult(SyncExtract<CusDecTaxSyncRow>.Empty);
        public Task<SyncExtract<CusDecInspectionSyncRow>> GetChangedCusDecInspectionsAsync(SyncWindow w, CancellationToken c) => Task.FromResult(SyncExtract<CusDecInspectionSyncRow>.Empty);
        public Task<SyncExtract<CusDecInspectionSectionTabSyncRow>> GetChangedCusDecInspectionSectionTabsAsync(SyncWindow w, CancellationToken c) => Task.FromResult(SyncExtract<CusDecInspectionSectionTabSyncRow>.Empty);

        public async IAsyncEnumerable<IReadOnlyList<CusDecPaymentSummarySyncRow>> ReadPaymentSummaryBatchesAsync(
            int batchSize, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            // Backfill must never run PaymentSummary.
            Interlocked.Increment(ref PaymentSummaryReads);
            await Task.Yield();
            yield break;
        }
    }

    private static ServiceProvider BuildServices(IAsycudaSyncService fake)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Default"] = TestConnectionString })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration, new TestHostEnvironment());
        services.AddScoped<IAsycudaSyncService>(_ => fake);
        return services.BuildServiceProvider();
    }

    private static CdnsDbContext NewDb() =>
        new(new DbContextOptionsBuilder<CdnsDbContext>()
            .UseNpgsql(TestConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options);

    public async Task InitializeAsync()
    {
        await using var db = NewDb();
        await RemoveTestRowsAsync(db);

        // Make sure the main worker's row exists, so "untouched" is a real check.
        _mainRowBefore = await db.TaskScheduleAppDetails.AsNoTracking().FirstOrDefaultAsync(a => a.AppId == MainWorkerAppId);
        if (_mainRowBefore is null)
        {
            _mainRowBefore = new TaskScheduleAppDetail
            {
                AppId = MainWorkerAppId,
                AppName = "AsycudaCusDecSync",
                LastRunDateTime = new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero),
                IsSuccess = true,
                Errors = "backfill test sentinel",
            };
            db.TaskScheduleAppDetails.Add(_mainRowBefore);
            await db.SaveChangesAsync();
            _insertedMainSentinel = true;
        }
    }

    public async Task DisposeAsync()
    {
        await using var db = NewDb();
        await RemoveTestRowsAsync(db);

        if (_insertedMainSentinel)
        {
            var sentinel = await db.TaskScheduleAppDetails.FirstOrDefaultAsync(a => a.AppId == MainWorkerAppId);
            if (sentinel is not null)
            {
                db.TaskScheduleAppDetails.Remove(sentinel);
                await db.SaveChangesAsync();
            }
        }
    }

    private static async Task RemoveTestRowsAsync(CdnsDbContext db)
    {
        db.CusDecItems.RemoveRange(await db.CusDecItems.Where(i => LimitTestIds.Contains(i.CusDecExternalSystemNumber)).ToListAsync());
        db.CusDecs.RemoveRange(await db.CusDecs.Where(c => LimitTestIds.Contains(c.CusDecExternalSystemNumber)).ToListAsync());
        db.CusDecs.RemoveRange(await db.CusDecs.Where(c => TestExternalIds.Contains(c.CusDecExternalSystemNumber)).ToListAsync());
        db.TaskScheduleAppDetails.RemoveRange(
            await db.TaskScheduleAppDetails.Where(a => a.AppId == BackfillRunner.BackfillAppId).ToListAsync());
        await db.SaveChangesAsync();
    }

    private async Task AssertMainRowUntouchedAsync(CdnsDbContext db)
    {
        var now = await db.TaskScheduleAppDetails.AsNoTracking().SingleAsync(a => a.AppId == MainWorkerAppId);
        Assert.Equal(_mainRowBefore!.LastRunDateTime, now.LastRunDateTime);
        Assert.Equal(_mainRowBefore.IsSuccess, now.IsSuccess);
        Assert.Equal(_mainRowBefore.Errors, now.Errors);
        Assert.Equal(_mainRowBefore.AppName, now.AppName);
    }

    private static async Task<(int ExitCode, string Output)> RunBackfillAsync(IAsycudaSyncService fake, BackfillArgs args)
    {
        using var provider = BuildServices(fake);
        var output = new StringWriter();
        var runner = new BackfillRunner(provider.GetRequiredService<IServiceScopeFactory>(), output);
        var exitCode = await runner.RunAsync(args, CancellationToken.None);
        return (exitCode, output.ToString());
    }

    [Fact]
    public async Task Backfill_ThreeChunks_WritesRows_AndAdvancesOnlyItsOwnRow()
    {
        var fake = new FakeAsycudaSyncService();

        var (exitCode, output) = await RunBackfillAsync(fake, new BackfillArgs(From, To, 24, Yes: true));

        Assert.Equal(0, exitCode);
        Assert.Contains($"database '{new NpgsqlConnectionStringBuilder(TestConnectionString).Database}'", output);
        Assert.Contains("[1/3]", output);
        Assert.Contains("[3/3]", output);

        // Three consecutive, gap-free 24 h windows from --from to --to.
        Assert.Equal(3, fake.CusDecWindows.Count);
        Assert.Equal(FromUtc, fake.CusDecWindows[0].StartUtc);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(TimeSpan.FromHours(24), fake.CusDecWindows[i].EndUtc - fake.CusDecWindows[i].StartUtc);
            if (i > 0) Assert.Equal(fake.CusDecWindows[i - 1].EndUtc, fake.CusDecWindows[i].StartUtc);
        }
        Assert.Equal(ToUtc, fake.CusDecWindows[2].EndUtc);
        Assert.Equal("2026-01-01 00:00:00", fake.CusDecWindows[0].StartColomboText);
        Assert.Equal(0, fake.PaymentSummaryReads);

        await using var db = NewDb();
        var written = await db.CusDecs.AsNoTracking()
            .Where(c => TestExternalIds.Contains(c.CusDecExternalSystemNumber))
            .OrderBy(c => c.CusDecExternalSystemNumber)
            .Select(c => c.CusDecNumber)
            .ToListAsync();
        Assert.Equal(new[] { "BACKFILL-0", "BACKFILL-1", "BACKFILL-2" }, written);

        var backfillRow = await db.TaskScheduleAppDetails.AsNoTracking().SingleAsync(a => a.AppId == BackfillRunner.BackfillAppId);
        Assert.Equal(BackfillRunner.AppName, backfillRow.AppName);
        Assert.True(backfillRow.IsSuccess);
        Assert.Null(backfillRow.Errors);
        Assert.Equal(new DateTimeOffset(ToUtc), backfillRow.LastRunDateTime);

        await AssertMainRowUntouchedAsync(db);
    }

    [Fact]
    public async Task Backfill_ChunkWithSkippedRows_StopsRun_DoesNotAdvance_AndLeavesWorkerRowUntouched()
    {
        var fake = new FakeAsycudaSyncService { SkipInChunk = 1 };

        var (exitCode, output) = await RunBackfillAsync(fake, new BackfillArgs(From, To, 24, Yes: true));

        Assert.Equal(1, exitCode);
        Assert.Contains("[2/3] Colombo 2026-01-02 00:00:00 to 2026-01-03 00:00:00 SKIPPED ROWS", output);
        Assert.Contains("123456", output);
        Assert.Contains("654321", output);
        Assert.DoesNotContain("[3/3]", output);
        Assert.Equal(2, fake.CusDecWindows.Count); // stopped: chunk 3 never read

        await using var db = NewDb();
        var backfillRow = await db.TaskScheduleAppDetails.AsNoTracking().SingleAsync(a => a.AppId == BackfillRunner.BackfillAppId);
        Assert.False(backfillRow.IsSuccess);
        Assert.Contains("CusDec: 2 row(s) skipped", backfillRow.Errors);
        // Still the end of chunk 1: the failing chunk 2 did not advance it.
        Assert.Equal(new DateTimeOffset(FromUtc.AddHours(24)), backfillRow.LastRunDateTime);

        await AssertMainRowUntouchedAsync(db);
    }

    [Fact]
    public async Task Backfill_Resumes_AfterStoredPoint()
    {
        var storedPoint = FromUtc.AddHours(24); // chunk 1 already done
        await using (var db = NewDb())
        {
            db.TaskScheduleAppDetails.Add(new TaskScheduleAppDetail
            {
                AppId = BackfillRunner.BackfillAppId,
                AppName = BackfillRunner.AppName,
                LastRunDateTime = new DateTimeOffset(storedPoint),
                IsSuccess = false,
                Errors = "earlier failure",
            });
            await db.SaveChangesAsync();
        }

        var fake = new FakeAsycudaSyncService();
        var (exitCode, output) = await RunBackfillAsync(fake, new BackfillArgs(From, To, 24, Yes: true));

        Assert.Equal(0, exitCode);
        Assert.Contains("Resuming from the stored backfill point 2026-01-02 00:00:00", output);
        Assert.Equal(2, fake.CusDecWindows.Count);
        Assert.Equal(storedPoint, fake.CusDecWindows[0].StartUtc);
        Assert.Equal(ToUtc, fake.CusDecWindows[1].EndUtc);

        await using (var db = NewDb())
        {
            var written = await db.CusDecs.AsNoTracking()
                .Where(c => TestExternalIds.Contains(c.CusDecExternalSystemNumber))
                .Select(c => c.CusDecNumber)
                .ToListAsync();
            Assert.DoesNotContain("BACKFILL-0", written);
            Assert.Equal(2, written.Count);

            var backfillRow = await db.TaskScheduleAppDetails.AsNoTracking().SingleAsync(a => a.AppId == BackfillRunner.BackfillAppId);
            Assert.True(backfillRow.IsSuccess);
            Assert.Null(backfillRow.Errors);
            Assert.Equal(new DateTimeOffset(ToUtc), backfillRow.LastRunDateTime);

            await AssertMainRowUntouchedAsync(db);
        }
    }

    [Fact]
    public async Task Backfill_WithoutYes_PrintsDatabaseAndWritesNothing()
    {
        var fake = new FakeAsycudaSyncService();

        var (exitCode, output) = await RunBackfillAsync(fake, new BackfillArgs(From, To, 24, Yes: false));

        Assert.Equal(BackfillRunner.RefusedExitCode, exitCode);
        Assert.Contains($"database '{new NpgsqlConnectionStringBuilder(TestConnectionString).Database}'", output);
        Assert.Contains("WARNING", output);
        Assert.Contains("--yes", output);
        Assert.Empty(fake.CusDecWindows);

        await using var db = NewDb();
        Assert.False(await db.TaskScheduleAppDetails.AnyAsync(a => a.AppId == BackfillRunner.BackfillAppId));
        Assert.False(await db.CusDecs.AnyAsync(c => TestExternalIds.Contains(c.CusDecExternalSystemNumber)));
        await AssertMainRowUntouchedAsync(db);
    }

    // Items only: the other child steps get no rows, so this test needs to clean up two tables.
    // The filter itself is covered for every step in LimitedAsycudaSyncServiceTests.
    private static ManyRowsAsycudaSyncService LimitFake(bool skip = false, bool fail = false) => new()
    {
        CusDecNumbers = [LimitTestIds[2], LimitTestIds[0], LimitTestIds[1]],
        ChildNumbers = LimitTestIds,
        SkipInItems = skip,
        ThrowInItems = fail,
    };

    [Fact]
    public async Task LimitedBackfill_WritesOnlyNCusDecsAndTheirChildren_AndSavesNoResumePoint()
    {
        // Only the CusDec and item steps may carry rows here.
        var fake = new ItemsOnly(LimitFake());

        var (exitCode, output) = await RunBackfillAsync(
            fake, new BackfillArgs(From, From.AddDays(1), 24, Yes: true, LimitCusDecs: 2));

        Assert.Equal(0, exitCode);
        Assert.Contains("CusDec: extracted 3, kept 2", output);
        Assert.Contains("CusDecItem: extracted 3, kept 2", output);
        Assert.Contains("Total rows written: CusDec=2, CusDecItem=2", output);
        Assert.Contains("Resume position NOT saved because --limit-cusdecs was used.", output);

        await using var db = NewDb();
        var cusDecs = await db.CusDecs.AsNoTracking()
            .Where(c => LimitTestIds.Contains(c.CusDecExternalSystemNumber))
            .Select(c => c.CusDecExternalSystemNumber).OrderBy(n => n).ToListAsync();
        var items = await db.CusDecItems.AsNoTracking()
            .Where(i => LimitTestIds.Contains(i.CusDecExternalSystemNumber))
            .Select(i => i.CusDecExternalSystemNumber).OrderBy(n => n).ToListAsync();
        Assert.Equal(LimitTestIds.Take(2), cusDecs);
        Assert.Equal(LimitTestIds.Take(2), items);
        Assert.False(await db.TaskScheduleAppDetails.AnyAsync(a => a.AppId == BackfillRunner.BackfillAppId));
        await AssertMainRowUntouchedAsync(db);
    }

    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 1)]
    public async Task LimitedBackfill_LeavesAnExistingResumeRowUnchanged(bool skip, bool fail, int expectedExit)
    {
        var storedPoint = new DateTimeOffset(FromUtc);
        await using (var db = NewDb())
        {
            db.TaskScheduleAppDetails.Add(new TaskScheduleAppDetail
            {
                AppId = BackfillRunner.BackfillAppId,
                AppName = BackfillRunner.AppName,
                LastRunDateTime = storedPoint,
                IsSuccess = true,
                Errors = "before",
            });
            await db.SaveChangesAsync();
        }

        var (exitCode, output) = await RunBackfillAsync(
            new ItemsOnly(LimitFake(skip, fail)), new BackfillArgs(From, To, 24, Yes: true, LimitCusDecs: 2));

        Assert.Equal(expectedExit, exitCode);
        Assert.Contains("Resume position NOT saved", output);

        await using var verify = NewDb();
        var row = await verify.TaskScheduleAppDetails.AsNoTracking().SingleAsync(a => a.AppId == BackfillRunner.BackfillAppId);
        Assert.Equal(storedPoint, row.LastRunDateTime);
        Assert.True(row.IsSuccess);
        Assert.Equal("before", row.Errors);
    }

    [Fact]
    public async Task LimitedBackfill_WithoutYes_PrintsLimitAndDatabase_AndWritesNothing()
    {
        var (exitCode, output) = await RunBackfillAsync(
            new ItemsOnly(LimitFake()), new BackfillArgs(From, To, 24, Yes: false, LimitCusDecs: 2));

        Assert.Equal(BackfillRunner.RefusedExitCode, exitCode);
        Assert.Contains("--limit-cusdecs 2", output);
        Assert.Contains($"database '{new NpgsqlConnectionStringBuilder(TestConnectionString).Database}'", output);
        Assert.Contains("Nothing written", output);

        await using var db = NewDb();
        Assert.False(await db.CusDecs.AnyAsync(c => LimitTestIds.Contains(c.CusDecExternalSystemNumber)));
        Assert.False(await db.TaskScheduleAppDetails.AnyAsync(a => a.AppId == BackfillRunner.BackfillAppId));
    }

    /// <summary>Passes CusDecs and items through and returns nothing for the other steps.</summary>
    private sealed class ItemsOnly(IAsycudaSyncService inner) : IAsycudaSyncService
    {
        public Task<SyncExtract<CusDecSyncRow>> GetChangedCusDecsAsync(SyncWindow w, CancellationToken c) => inner.GetChangedCusDecsAsync(w, c);
        public Task<SyncExtract<CusDecItemSyncRow>> GetChangedCusDecItemsAsync(SyncWindow w, CancellationToken c) => inner.GetChangedCusDecItemsAsync(w, c);
        public Task<SyncExtract<CusDecContainerSyncRow>> GetChangedCusDecContainersAsync(SyncWindow w, CancellationToken c) => Task.FromResult(SyncExtract<CusDecContainerSyncRow>.Empty);
        public Task<SyncExtract<CusDecContainerSyncRow>> GetChangedDispatchCusDecContainersAsync(SyncWindow w, CancellationToken c) => Task.FromResult(SyncExtract<CusDecContainerSyncRow>.Empty);
        public Task<SyncExtract<CusDecContainerStatusSyncRow>> GetChangedCusDecContainerStatusesAsync(SyncWindow w, CancellationToken c) => Task.FromResult(SyncExtract<CusDecContainerStatusSyncRow>.Empty);
        public Task<SyncExtract<CusDecStatusSyncRow>> GetChangedCusDecStatusesAsync(SyncWindow w, CancellationToken c) => Task.FromResult(SyncExtract<CusDecStatusSyncRow>.Empty);
        public Task<SyncExtract<CusDecStatusSyncRow>> GetChangedCusDecExitNotesAsync(SyncWindow w, CancellationToken c) => Task.FromResult(SyncExtract<CusDecStatusSyncRow>.Empty);
        public Task<SyncExtract<CusDecInspectStatusSyncRow>> GetChangedCusDecInspectStatusesAsync(SyncWindow w, CancellationToken c) => Task.FromResult(SyncExtract<CusDecInspectStatusSyncRow>.Empty);
        public Task<SyncExtract<CusDecTaxSyncRow>> GetChangedCusDecTaxesAsync(SyncWindow w, CancellationToken c) => Task.FromResult(SyncExtract<CusDecTaxSyncRow>.Empty);
        public Task<SyncExtract<CusDecInspectionSyncRow>> GetChangedCusDecInspectionsAsync(SyncWindow w, CancellationToken c) => Task.FromResult(SyncExtract<CusDecInspectionSyncRow>.Empty);
        public Task<SyncExtract<CusDecInspectionSectionTabSyncRow>> GetChangedCusDecInspectionSectionTabsAsync(SyncWindow w, CancellationToken c) => Task.FromResult(SyncExtract<CusDecInspectionSectionTabSyncRow>.Empty);
        public IAsyncEnumerable<IReadOnlyList<CusDecPaymentSummarySyncRow>> ReadPaymentSummaryBatchesAsync(int batchSize, CancellationToken c) => inner.ReadPaymentSummaryBatchesAsync(batchSize, c);
    }
}
