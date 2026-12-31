using Cdns.Application.DTOs.Sync;
using Cdns.Infrastructure;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Cdns.Application.Interfaces;
using WorkerService = Cdns.Worker.Worker;
using PaymentSummaryWorkerService = Cdns.Worker.PaymentSummaryWorker;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.FileProviders;
using System.Runtime.CompilerServices;

namespace Cdns.Infrastructure.Tests.Sync;

public class CusDecSyncProcessorTests
{
    private static readonly Guid AsycudaSyncAppId = new("3f2a9c1e-6b7d-4e3a-9f0a-5d8c4b1e2a77");
    private const string AsycudaSyncAppName = "AsycudaCusDecSync";
    // Same connection string as appsettings.Development.json's "Default" entry —
    // this test writes real rows into your local dev Postgres.
    private static readonly string TestConnectionString =
    Environment.GetEnvironmentVariable("CDNS_TEST_CONNECTION")
    ?? "Host=localhost;Port=5432;Database=cdns_test;Username=postgres;Password=postgres";

    // An external system number that's extremely unlikely to collide with any real
    // ASYCUDA instance ID, so this test never touches real data even accidentally.
    private const long TestExternalId = 777777777L;

    // PaymentSummaryWorker's own app-detail row (must match PaymentSummaryWorker), and a TIN
    // prefix no real trader has, so the PaymentSummary worker tests only touch their own rows.
    private static readonly Guid PaymentSummarySyncAppId = new("e0234fe0-1d16-435d-a8db-46114357d760");
    private const string PaymentSummarySyncAppName = "AsycudaPaymentSummarySync";
    private const string PaymentSummaryTinPrefix = "PSWRK";

        private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Cdns.Infrastructure.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static ServiceProvider BuildServices()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = TestConnectionString,
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration, new TestHostEnvironment());
        return services.BuildServiceProvider();
    }

        private static ServiceProvider BuildServicesWithFakeAsycudaSync(bool shouldThrow) =>
        BuildServicesWithFakeAsycudaSync(new FakeAsycudaSyncService(shouldThrow));

    private static ServiceProvider BuildServicesWithFakeAsycudaSync(FakeAsycudaSyncService fake, string? postgresConnectionString = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = postgresConnectionString ?? TestConnectionString,
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
                services.AddInfrastructure(configuration, new TestHostEnvironment());

        // Overrides the real Oracle-backed sync service — this test only exercises
        // the Worker's watermark logic, never real Oracle.
        services.AddScoped<IAsycudaSyncService>(_ => fake);

        return services.BuildServiceProvider();
    }

    private sealed class FakeAsycudaSyncService : IAsycudaSyncService
    {
        private readonly bool _shouldThrow;
        private readonly SyncExtract<CusDecSyncRow> _cusDecs;
        private readonly IReadOnlyList<IReadOnlyList<CusDecPaymentSummarySyncRow>> _paymentSummaryBatches;
        private readonly int? _throwAfterPaymentSummaryBatches;

        /// <param name="paymentSummaryBatches">Batches ReadPaymentSummaryBatchesAsync yields. Default: none.</param>
        /// <param name="throwAfterPaymentSummaryBatches">
        /// If set, ReadPaymentSummaryBatchesAsync throws after yielding this many batches.
        /// </param>
        public FakeAsycudaSyncService(
            bool shouldThrow,
            SyncExtract<CusDecSyncRow>? cusDecs = null,
            IReadOnlyList<IReadOnlyList<CusDecPaymentSummarySyncRow>>? paymentSummaryBatches = null,
            int? throwAfterPaymentSummaryBatches = null)
        {
            _shouldThrow = shouldThrow;
            _cusDecs = cusDecs ?? SyncExtract<CusDecSyncRow>.Empty;
            _paymentSummaryBatches = paymentSummaryBatches ?? Array.Empty<IReadOnlyList<CusDecPaymentSummarySyncRow>>();
            _throwAfterPaymentSummaryBatches = throwAfterPaymentSummaryBatches;
        }

        // How many times ReadPaymentSummaryBatchesAsync was started (one per PaymentSummary cycle).
        public int PaymentSummaryReads;

        // Every window the worker passed in, in call order (one per extraction step).
        public List<SyncWindow> ReceivedWindows { get; } = new();

        public Task<SyncExtract<CusDecSyncRow>> GetChangedCusDecsAsync(SyncWindow window, CancellationToken cancellationToken)
        {
            ReceivedWindows.Add(window);

            if (_shouldThrow)
            {
                throw new InvalidOperationException("Simulated Oracle failure for watermark test.");
            }

            return Task.FromResult(_cusDecs);
        }

        public Task<SyncExtract<CusDecItemSyncRow>> GetChangedCusDecItemsAsync(SyncWindow window, CancellationToken cancellationToken)
        {
            ReceivedWindows.Add(window);
            return Task.FromResult(SyncExtract<CusDecItemSyncRow>.Empty);
        }

        public Task<SyncExtract<CusDecContainerSyncRow>> GetChangedCusDecContainersAsync(SyncWindow window, CancellationToken cancellationToken)
        {
            ReceivedWindows.Add(window);
            return Task.FromResult(SyncExtract<CusDecContainerSyncRow>.Empty);
        }

        public Task<SyncExtract<CusDecContainerSyncRow>> GetChangedDispatchCusDecContainersAsync(SyncWindow window, CancellationToken cancellationToken)
        {
            ReceivedWindows.Add(window);
            return Task.FromResult(SyncExtract<CusDecContainerSyncRow>.Empty);
        }

        public Task<SyncExtract<CusDecContainerStatusSyncRow>> GetChangedCusDecContainerStatusesAsync(SyncWindow window, CancellationToken cancellationToken)
        {
            ReceivedWindows.Add(window);
            return Task.FromResult(SyncExtract<CusDecContainerStatusSyncRow>.Empty);
        }

        public Task<SyncExtract<CusDecStatusSyncRow>> GetChangedCusDecStatusesAsync(SyncWindow window, CancellationToken cancellationToken)
        {
            ReceivedWindows.Add(window);
            return Task.FromResult(SyncExtract<CusDecStatusSyncRow>.Empty);
        }

        public Task<SyncExtract<CusDecStatusSyncRow>> GetChangedCusDecExitNotesAsync(SyncWindow window, CancellationToken cancellationToken)
        {
            ReceivedWindows.Add(window);
            return Task.FromResult(SyncExtract<CusDecStatusSyncRow>.Empty);
        }

        public Task<SyncExtract<CusDecInspectStatusSyncRow>> GetChangedCusDecInspectStatusesAsync(SyncWindow window, CancellationToken cancellationToken)
        {
            ReceivedWindows.Add(window);
            return Task.FromResult(SyncExtract<CusDecInspectStatusSyncRow>.Empty);
        }

        public Task<SyncExtract<CusDecTaxSyncRow>> GetChangedCusDecTaxesAsync(SyncWindow window, CancellationToken cancellationToken)
        {
            ReceivedWindows.Add(window);
            return Task.FromResult(SyncExtract<CusDecTaxSyncRow>.Empty);
        }

        public Task<SyncExtract<CusDecInspectionSyncRow>> GetChangedCusDecInspectionsAsync(SyncWindow window, CancellationToken cancellationToken)
        {
            ReceivedWindows.Add(window);
            return Task.FromResult(SyncExtract<CusDecInspectionSyncRow>.Empty);
        }

        public Task<SyncExtract<CusDecInspectionSectionTabSyncRow>> GetChangedCusDecInspectionSectionTabsAsync(SyncWindow window, CancellationToken cancellationToken)
        {
            ReceivedWindows.Add(window);
            return Task.FromResult(SyncExtract<CusDecInspectionSectionTabSyncRow>.Empty);
        }

        public async IAsyncEnumerable<IReadOnlyList<CusDecPaymentSummarySyncRow>> ReadPaymentSummaryBatchesAsync(
            int batchSize, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref PaymentSummaryReads);

            for (var i = 0; i < _paymentSummaryBatches.Count; i++)
            {
                if (_throwAfterPaymentSummaryBatches == i)
                {
                    throw new InvalidOperationException("Simulated Oracle failure mid-read for PaymentSummary test.");
                }

                await Task.Yield();
                yield return _paymentSummaryBatches[i];
            }

            if (_throwAfterPaymentSummaryBatches is not null && _throwAfterPaymentSummaryBatches >= _paymentSummaryBatches.Count)
            {
                throw new InvalidOperationException("Simulated Oracle failure mid-read for PaymentSummary test.");
            }
        }
    }

    [Fact]
    public async Task Worker_ProcessesGoodRowsButDoesNotAdvanceWatermark_WhenRowsWereSkipped()
    {
        var previousRunTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var goodRow = new CusDecSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            CusDecNumber = "TEST-SKIP-0001",
            CusDecType = "IM",
            GlobalIdentity = Guid.NewGuid(),
        };
        var fake = new FakeAsycudaSyncService(
            shouldThrow: false,
            cusDecs: new SyncExtract<CusDecSyncRow>(new[] { goodRow }, 3, new[] { "111111", "222222" }));

        using var provider = BuildServicesWithFakeAsycudaSync(fake);

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
            var leftoverApp = await db.TaskScheduleAppDetails.FirstOrDefaultAsync(a => a.AppId == AsycudaSyncAppId);
            if (leftoverApp is not null)
            {
                db.TaskScheduleAppDetails.Remove(leftoverApp);
            }
            var leftoverCusDec = await db.CusDecs.FirstOrDefaultAsync(c => c.CusDecExternalSystemNumber == TestExternalId);
            if (leftoverCusDec is not null)
            {
                db.CusDecs.Remove(leftoverCusDec);
            }
            await db.SaveChangesAsync();

            db.TaskScheduleAppDetails.Add(new Cdns.Domain.Entities.SystemInfrastructureAuditing.TaskScheduleAppDetail
            {
                AppId = AsycudaSyncAppId,
                AppName = AsycudaSyncAppName,
                LastRunDateTime = previousRunTime,
                IsSuccess = true,
                Errors = null,
            });
            await db.SaveChangesAsync();
        }

        var scopeFactory = provider.GetRequiredService<IServiceScopeFactory>();
        var logger = provider.GetRequiredService<ILogger<WorkerService>>();
        var worker = new WorkerService(scopeFactory, DefaultSyncOptions(), logger);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            // Wait for the first cycle to save, rather than a fixed delay: this cycle
            // writes a real CusDec, and stopping mid-cycle would skip the save.
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < deadline)
            {
                using var pollScope = provider.CreateScope();
                var pollDb = pollScope.ServiceProvider.GetRequiredService<CdnsDbContext>();
                var current = await pollDb.TaskScheduleAppDetails.AsNoTracking()
                    .FirstOrDefaultAsync(a => a.AppId == AsycudaSyncAppId);
                if (current?.Errors is not null)
                {
                    break;
                }
                await Task.Delay(100);
            }
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
            var appDetail = await db.TaskScheduleAppDetails.FirstOrDefaultAsync(a => a.AppId == AsycudaSyncAppId);
            var processed = await db.CusDecs.FirstOrDefaultAsync(c => c.CusDecExternalSystemNumber == TestExternalId);

            Assert.NotNull(appDetail);
            Assert.False(appDetail!.IsSuccess);
            Assert.Equal(previousRunTime, appDetail.LastRunDateTime); // watermark NOT advanced
            Assert.NotNull(appDetail.Errors);
            Assert.Contains("CusDec: 3 row(s) skipped", appDetail.Errors);
            Assert.Contains("111111", appDetail.Errors);
            Assert.Contains("222222", appDetail.Errors);

            // The good row was still processed.
            Assert.NotNull(processed);
            Assert.Equal("TEST-SKIP-0001", processed!.CusDecNumber);

            // All eleven extraction steps got the same window: watermark minus the 3-hour overlap
            // (Worker.SyncOverlap), up to the run's start.
            Assert.Equal(11, fake.ReceivedWindows.Count);
            Assert.All(fake.ReceivedWindows, w => Assert.Equal(fake.ReceivedWindows[0], w));
            Assert.Equal(previousRunTime.UtcDateTime.AddHours(-3), fake.ReceivedWindows[0].StartUtc);
            Assert.True(fake.ReceivedWindows[0].EndUtc > previousRunTime.UtcDateTime);

            db.CusDecs.Remove(processed);
            db.TaskScheduleAppDetails.Remove(appDetail);
            await db.SaveChangesAsync();
        }
    }

        [Fact]
    public async Task Worker_AdvancesWatermark_OnSuccessfulSync()
    {
        using var provider = BuildServicesWithFakeAsycudaSync(shouldThrow: false);

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
            var leftover = await db.TaskScheduleAppDetails.FirstOrDefaultAsync(a => a.AppId == AsycudaSyncAppId);
            if (leftover is not null)
            {
                db.TaskScheduleAppDetails.Remove(leftover);
                await db.SaveChangesAsync();
            }
        }

        var scopeFactory = provider.GetRequiredService<IServiceScopeFactory>();
        var logger = provider.GetRequiredService<ILogger<WorkerService>>();
        var worker = new WorkerService(scopeFactory, DefaultSyncOptions(), logger);

        await worker.StartAsync(CancellationToken.None);
        await Task.Delay(1000); // let the first sync cycle run
        await worker.StopAsync(CancellationToken.None);

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
            var appDetail = await db.TaskScheduleAppDetails.FirstOrDefaultAsync(a => a.AppId == AsycudaSyncAppId);

            Assert.NotNull(appDetail);
            Assert.True(appDetail!.IsSuccess);
            Assert.NotNull(appDetail.LastRunDateTime);
            Assert.Null(appDetail.Errors);

            db.TaskScheduleAppDetails.Remove(appDetail);
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task Worker_DoesNotAdvanceWatermark_OnFailedSync()
    {
        using var provider = BuildServicesWithFakeAsycudaSync(shouldThrow: true);

        var previousRunTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
            var leftover = await db.TaskScheduleAppDetails.FirstOrDefaultAsync(a => a.AppId == AsycudaSyncAppId);
            if (leftover is not null)
            {
                db.TaskScheduleAppDetails.Remove(leftover);
                await db.SaveChangesAsync();
            }

            db.TaskScheduleAppDetails.Add(new Cdns.Domain.Entities.SystemInfrastructureAuditing.TaskScheduleAppDetail
            {
                AppId = AsycudaSyncAppId,
                AppName = AsycudaSyncAppName,
                LastRunDateTime = previousRunTime,
                IsSuccess = true,
                Errors = null,
            });
            await db.SaveChangesAsync();
        }

        var scopeFactory = provider.GetRequiredService<IServiceScopeFactory>();
        var logger = provider.GetRequiredService<ILogger<WorkerService>>();
        var worker = new WorkerService(scopeFactory, DefaultSyncOptions(), logger);

        await worker.StartAsync(CancellationToken.None);
        await Task.Delay(1000);
        await worker.StopAsync(CancellationToken.None);

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
            var appDetail = await db.TaskScheduleAppDetails.FirstOrDefaultAsync(a => a.AppId == AsycudaSyncAppId);

            Assert.NotNull(appDetail);
            Assert.False(appDetail!.IsSuccess);
            Assert.Equal(previousRunTime, appDetail.LastRunDateTime); // watermark NOT advanced
            Assert.NotNull(appDetail.Errors);

            db.TaskScheduleAppDetails.Remove(appDetail);
            await db.SaveChangesAsync();
        }
    }

    // Switched on, with the default timing (10-minute interval, 3-hour overlap).
    private static Microsoft.Extensions.Options.IOptions<Cdns.Worker.SyncOptions> DefaultSyncOptions() =>
        Microsoft.Extensions.Options.Options.Create(new Cdns.Worker.SyncOptions { Enabled = true });

    // PaymentSummaryWorker normally waits 10 minutes before its first cycle; tests start it at once.
    private static Microsoft.Extensions.Options.IOptions<Cdns.Worker.SyncOptions> NoInitialDelaySyncOptions() =>
        Microsoft.Extensions.Options.Options.Create(new Cdns.Worker.SyncOptions { Enabled = true, PaymentSummaryInitialDelay = TimeSpan.Zero });

    [Fact]
    public async Task PaymentSummaryWorker_DoesNotStartAFirstCycle_BeforeTheInitialDelay()
    {
        var fake = new FakeAsycudaSyncService(shouldThrow: false);
        using var provider = BuildServicesWithFakeAsycudaSync(fake);

        // Default options: the first cycle waits 10 minutes, so nothing runs (and no database
        // is touched) during this test.
        var worker = new PaymentSummaryWorkerService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            DefaultSyncOptions(),
            provider.GetRequiredService<ILogger<PaymentSummaryWorkerService>>());

        await worker.StartAsync(CancellationToken.None);
        await Task.Delay(1000);
        Assert.Equal(0, fake.PaymentSummaryReads);
        Assert.False(worker.ExecuteTask!.IsCompleted);

        await worker.StopAsync(CancellationToken.None);
        Assert.True(worker.ExecuteTask!.IsCompletedSuccessfully);
        Assert.Equal(0, fake.PaymentSummaryReads);
    }

    // Records log entries so a test can see what a worker logged.
    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public System.Collections.Concurrent.ConcurrentQueue<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Enqueue((logLevel, formatter(state, exception), exception));
    }

    [Fact]
    public async Task Worker_KeepsRunning_WhenLoadingTheAppDetailRowThrows()
    {
        // Nothing listens on port 1, so the very first query (loading the app-detail row) fails
        // with a connection error before any sync step runs. No database is touched.
        using var provider = BuildServicesWithFakeAsycudaSync(
            new FakeAsycudaSyncService(shouldThrow: false),
            postgresConnectionString: "Host=127.0.0.1;Port=1;Database=cdns_test;Username=postgres;Password=unused;Timeout=3");

        var logger = new RecordingLogger<WorkerService>();
        var worker = new WorkerService(provider.GetRequiredService<IServiceScopeFactory>(), DefaultSyncOptions(), logger);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < deadline && !logger.Entries.Any(e => e.Level == LogLevel.Error))
            {
                await Task.Delay(100);
            }

            // The outer catch logged the failure...
            var error = Assert.Single(logger.Entries, e => e.Level == LogLevel.Error);
            Assert.Contains("could not record its result", error.Message);
            Assert.NotNull(error.Exception);

            // ...and the hosted service is still running (waiting for its next cycle), not
            // completed or faulted.
            Assert.NotNull(worker.ExecuteTask);
            Assert.False(worker.ExecuteTask!.IsCompleted);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        // Stopped cleanly, not faulted.
        Assert.True(worker.ExecuteTask!.IsCompletedSuccessfully);
    }

    private static CusDecPaymentSummarySyncRow PaymentSummaryRow(string pair, decimal cif, decimal tax, decimal recoveries) => new()
    {
        DeclarantTinNumber = PaymentSummaryTinPrefix + "D" + pair,
        ConsigneeTinNumber = PaymentSummaryTinPrefix + "C" + pair,
        TotalCif = cif,
        TotalTaxPaid = tax,
        InspectionRecoveries = recoveries,
    };

    // Removes every row the PaymentSummary worker tests create: the PSWRK pairs and the worker's
    // own app-detail row.
    private static async Task CleanupPaymentSummaryWorkerAsync(ServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        await db.CusDecPaymentSummaries
            .Where(p => p.DeclarantTinNumber!.StartsWith(PaymentSummaryTinPrefix)
                     || p.ConsigneeTinNumber!.StartsWith(PaymentSummaryTinPrefix))
            .ExecuteDeleteAsync();
        await db.TaskScheduleAppDetails
            .Where(a => a.AppId == PaymentSummarySyncAppId)
            .ExecuteDeleteAsync();
    }

    // Polls until the worker has saved a result for its first cycle (success or failure).
    private static async Task WaitForPaymentSummaryResultAsync(ServiceProvider provider, DateTimeOffset? previousRunTime)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            using var pollScope = provider.CreateScope();
            var pollDb = pollScope.ServiceProvider.GetRequiredService<CdnsDbContext>();
            var current = await pollDb.TaskScheduleAppDetails.AsNoTracking()
                .FirstOrDefaultAsync(a => a.AppId == PaymentSummarySyncAppId);
            if (current is not null && (current.Errors is not null || current.LastRunDateTime != previousRunTime))
            {
                return;
            }
            await Task.Delay(100);
        }
    }

    [Fact]
    public async Task PaymentSummaryWorker_ProcessesEveryBatchAndRecordsSuccess()
    {
        var fake = new FakeAsycudaSyncService(
            shouldThrow: false,
            paymentSummaryBatches: new IReadOnlyList<CusDecPaymentSummarySyncRow>[]
            {
                new[] { PaymentSummaryRow("1", 100m, 10m, 1m), PaymentSummaryRow("2", 200m, 20m, 2m) },
                new[] { PaymentSummaryRow("3", 300m, 30m, 3m) },
            });

        using var provider = BuildServicesWithFakeAsycudaSync(fake);
        await CleanupPaymentSummaryWorkerAsync(provider);

        try
        {
            var worker = new PaymentSummaryWorkerService(
                provider.GetRequiredService<IServiceScopeFactory>(),
                NoInitialDelaySyncOptions(),
                provider.GetRequiredService<ILogger<PaymentSummaryWorkerService>>());

            var beforeStart = DateTimeOffset.UtcNow;
            await worker.StartAsync(CancellationToken.None);
            try
            {
                await WaitForPaymentSummaryResultAsync(provider, previousRunTime: null);
            }
            finally
            {
                await worker.StopAsync(CancellationToken.None);
            }

            using var scope = provider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();

            var appDetail = await db.TaskScheduleAppDetails.AsNoTracking()
                .SingleAsync(a => a.AppId == PaymentSummarySyncAppId);
            Assert.Equal(PaymentSummarySyncAppName, appDetail.AppName);
            Assert.True(appDetail.IsSuccess);
            Assert.Null(appDetail.Errors);
            Assert.NotNull(appDetail.LastRunDateTime);
            Assert.True(appDetail.LastRunDateTime >= beforeStart.AddSeconds(-1));

            // Both batches were processed.
            var stored = await db.CusDecPaymentSummaries.AsNoTracking()
                .Where(p => p.DeclarantTinNumber!.StartsWith(PaymentSummaryTinPrefix))
                .OrderBy(p => p.DeclarantTinNumber)
                .ToListAsync();
            Assert.Equal(3, stored.Count);
            Assert.Equal(new[] { "PSWRKD1", "PSWRKD2", "PSWRKD3" }, stored.Select(p => p.DeclarantTinNumber));
            Assert.Equal(new[] { "PSWRKC1", "PSWRKC2", "PSWRKC3" }, stored.Select(p => p.ConsigneeTinNumber));
            Assert.Equal(new decimal?[] { 100m, 200m, 300m }, stored.Select(p => p.TotalCif));
            Assert.Equal(new decimal?[] { 10m, 20m, 30m }, stored.Select(p => p.TotalTaxPaid));
            Assert.Equal(new decimal?[] { 1m, 2m, 3m }, stored.Select(p => p.InspectionRecoveries));

            Assert.Equal(1, fake.PaymentSummaryReads);
        }
        finally
        {
            await CleanupPaymentSummaryWorkerAsync(provider);
        }
    }

    [Fact]
    public async Task PaymentSummaryWorker_RecordsFailureKeepsWatermarkAndKeepsRunning_WhenReadThrowsMidway()
    {
        var previousRunTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        // One batch is yielded, then the read throws before the second.
        var fake = new FakeAsycudaSyncService(
            shouldThrow: false,
            paymentSummaryBatches: new IReadOnlyList<CusDecPaymentSummarySyncRow>[]
            {
                new[] { PaymentSummaryRow("1", 100m, 10m, 1m) },
                new[] { PaymentSummaryRow("2", 200m, 20m, 2m) },
            },
            throwAfterPaymentSummaryBatches: 1);

        using var provider = BuildServicesWithFakeAsycudaSync(fake);
        await CleanupPaymentSummaryWorkerAsync(provider);

        try
        {
            using (var scope = provider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
                db.TaskScheduleAppDetails.Add(new Cdns.Domain.Entities.SystemInfrastructureAuditing.TaskScheduleAppDetail
                {
                    AppId = PaymentSummarySyncAppId,
                    AppName = PaymentSummarySyncAppName,
                    LastRunDateTime = previousRunTime,
                    IsSuccess = true,
                    Errors = null,
                });
                await db.SaveChangesAsync();
            }

            var worker = new PaymentSummaryWorkerService(
                provider.GetRequiredService<IServiceScopeFactory>(),
                NoInitialDelaySyncOptions(),
                provider.GetRequiredService<ILogger<PaymentSummaryWorkerService>>());

            await worker.StartAsync(CancellationToken.None);
            try
            {
                await WaitForPaymentSummaryResultAsync(provider, previousRunTime);

                // The failure was swallowed: the hosted service is still running (waiting for
                // its next hourly cycle), not completed or faulted.
                Assert.NotNull(worker.ExecuteTask);
                Assert.False(worker.ExecuteTask!.IsCompleted);
            }
            finally
            {
                await worker.StopAsync(CancellationToken.None);
            }

            // Stopped cleanly, not faulted.
            Assert.True(worker.ExecuteTask!.IsCompletedSuccessfully);

            using (var scope = provider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();

                var appDetail = await db.TaskScheduleAppDetails.AsNoTracking()
                    .SingleAsync(a => a.AppId == PaymentSummarySyncAppId);
                Assert.False(appDetail.IsSuccess);
                Assert.Equal(previousRunTime, appDetail.LastRunDateTime); // NOT advanced
                Assert.NotNull(appDetail.Errors);
                Assert.Contains("Simulated Oracle failure mid-read", appDetail.Errors);

                // The batch written before the failure stays written; the second never arrived.
                var stored = await db.CusDecPaymentSummaries.AsNoTracking()
                    .Where(p => p.DeclarantTinNumber!.StartsWith(PaymentSummaryTinPrefix))
                    .Select(p => p.DeclarantTinNumber)
                    .ToListAsync();
                Assert.Equal(new[] { "PSWRKD1" }, stored);
            }

            Assert.Equal(1, fake.PaymentSummaryReads);
        }
        finally
        {
            await CleanupPaymentSummaryWorkerAsync(provider);
        }
    }

    [Fact]
    public async Task ProcessAsync_InsertsNewCusDec_WhenNoneExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecSyncProcessor>();

        var leftover = await db.CusDecs.FirstOrDefaultAsync(c => c.CusDecExternalSystemNumber == TestExternalId);
        if (leftover is not null)
        {
            db.CusDecs.Remove(leftover);
            await db.SaveChangesAsync();
        }

        var row = new CusDecSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            CusDecNumber = "TEST-0001",
            DeclarantTinNumber = "123456789",
            ConsigneeTinNumber = "987654321",
            InvoiceValue = 1000m,
            CusDecType = "IM",
            ConsigneeCompanyName = "Test Consignee",
            SupplierCompanyName = "Test Supplier",
            GlobalIdentity = Guid.NewGuid(),
            RegistrationDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        };

        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var inserted = await db.CusDecs
        .FirstOrDefaultAsync(c => c.CusDecExternalSystemNumber == TestExternalId);

        Assert.NotNull(inserted);
        Assert.Equal("TEST-0001", inserted!.CusDecNumber);
        Assert.Equal("Test Consignee", inserted.ConsigneeCompanyName);
        Assert.Equal("Test Supplier", inserted.SupplierCompanyName);

        Assert.Null(inserted.BlNumber);
        Assert.Null(inserted.NoOfItems);
        Assert.Null(inserted.Exporter);
        Assert.Null(inserted.DeclarantCompanyName);

        db.CusDecs.Remove(inserted);
        await db.SaveChangesAsync();

    }
        [Fact]
    public async Task ProcessAsync_UpdatesOnlyLegacySpecifiedFields_WhenCusDecAlreadyExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecSyncProcessor>();

        var leftover = await db.CusDecs.FirstOrDefaultAsync(c => c.CusDecExternalSystemNumber == TestExternalId);
        if (leftover is not null)
        {
            db.CusDecs.Remove(leftover);
            await db.SaveChangesAsync();
        }

        // Seed an existing CusDec directly (bypassing the processor), with values that
        // should NOT change on update — only the six legacy-specified fields should.
        var originalCusDecNumber = "ORIGINAL-0001";
        var originalInvoiceValue = 500m;
        var originalOrigin = "LK";

        db.CusDecs.Add(new Cdns.Domain.Entities.CusdecTables.CusDec
        {
            CusDecExternalSystemNumber = TestExternalId,
            CusDecNumber = originalCusDecNumber,
            DeclarantTinNumber = "123456789",
            ConsigneeTinNumber = "987654321",
            InvoiceValue = originalInvoiceValue,
            Origin = originalOrigin,
            GlobalIdentity = Guid.NewGuid(),
            NoOfContainers = 0,
            LastSyncDateTime = DateTime.UtcNow.AddDays(-1),
        });
        await db.SaveChangesAsync();

        // Detach everything so the processor starts with a clean change tracker,
        // same as it would in a real sync run.
        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            entry.State = EntityState.Detached;
        }

        var newReleaseDate = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc);

        var row = new CusDecSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            CusDecNumber = "SHOULD-NOT-OVERWRITE",
            DeclarantTinNumber = "123456789",
            ConsigneeTinNumber = "987654321",
            InvoiceValue = 999999m,
            Origin = "SHOULD-NOT-OVERWRITE",
            ReleaseDate = newReleaseDate,
            ConsigneeCompanyName = "Updated Consignee",
            SupplierCompanyName = "Updated Supplier",
            GlobalIdentity = Guid.NewGuid(),
        };

        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var updated = await db.CusDecs
            .FirstOrDefaultAsync(c => c.CusDecExternalSystemNumber == TestExternalId);

        Assert.NotNull(updated);

        // These should have changed:
        Assert.Equal(newReleaseDate, updated!.ReleaseDate);
        Assert.Equal("Updated Consignee", updated.ConsigneeCompanyName);
        Assert.Equal("Updated Supplier", updated.SupplierCompanyName);

        // Everything else should be untouched by the update path:
        Assert.Equal(originalCusDecNumber, updated.CusDecNumber);
        Assert.Equal(originalInvoiceValue, updated.InvoiceValue);
        Assert.Equal(originalOrigin, updated.Origin);

        db.CusDecs.Remove(updated);
        await db.SaveChangesAsync();
    }
        [Fact]
    public async Task ProcessAsync_SetsCompanyIds_WhenTinMatchesExistingCompany()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecSyncProcessor>();

        var leftover = await db.CusDecs.FirstOrDefaultAsync(c => c.CusDecExternalSystemNumber == TestExternalId);
        if (leftover is not null)
        {
            db.CusDecs.Remove(leftover);
            await db.SaveChangesAsync();
        }

        // Use a TIN longer than 9 chars to prove the truncate-to-9 matching logic works,
        // same as legacy's LEFT(TinNumber, 9) behavior.
        var declarantTinFull = "111222333999"; // truncates to "111222333"
        var consigneeTinFull = "444555666888"; // truncates to "444555666"

        var declarantCompanyName = "Test Declarant Co " + Guid.NewGuid();
        var consigneeCompanyName = "Test Consignee Co " + Guid.NewGuid();

        var existingDeclarant = await db.Companies.FirstOrDefaultAsync(c => c.TinNumber == "111222333");
        if (existingDeclarant is not null)
        {
            db.Companies.Remove(existingDeclarant);
        }
        var existingConsignee = await db.Companies.FirstOrDefaultAsync(c => c.TinNumber == "444555666");
        if (existingConsignee is not null)
        {
            db.Companies.Remove(existingConsignee);
        }
        await db.SaveChangesAsync();

        db.Companies.Add(new Cdns.Domain.Entities.CompanySubscriptionManagement.Company
        {
            CompanyName = declarantCompanyName,
            TinNumber = "111222333",
        });
        db.Companies.Add(new Cdns.Domain.Entities.CompanySubscriptionManagement.Company
        {
            CompanyName = consigneeCompanyName,
            TinNumber = "444555666",
        });
        await db.SaveChangesAsync();

        var declarantCompanyId = await db.Companies
            .Where(c => c.TinNumber == "111222333")
            .Select(c => c.CompanyId)
            .FirstAsync();
        var consigneeCompanyId = await db.Companies
            .Where(c => c.TinNumber == "444555666")
            .Select(c => c.CompanyId)
            .FirstAsync();

        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            entry.State = EntityState.Detached;
        }

        var row = new CusDecSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            CusDecNumber = "TEST-TIN-0001",
            DeclarantTinNumber = declarantTinFull,
            ConsigneeTinNumber = consigneeTinFull,
            GlobalIdentity = Guid.NewGuid(),
        };

        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var inserted = await db.CusDecs
            .FirstOrDefaultAsync(c => c.CusDecExternalSystemNumber == TestExternalId);

        Assert.NotNull(inserted);
        Assert.Equal(declarantCompanyId, inserted!.DeclarantCompanyId);
        Assert.Equal(consigneeCompanyId, inserted.ConsigneeCompanyId);

        db.CusDecs.Remove(inserted);
        await db.SaveChangesAsync();

        var declarantCompany = await db.Companies.FirstAsync(c => c.CompanyId == declarantCompanyId);
        var consigneeCompany = await db.Companies.FirstAsync(c => c.CompanyId == consigneeCompanyId);
        db.Companies.Remove(declarantCompany);
        db.Companies.Remove(consigneeCompany);
        await db.SaveChangesAsync();
    }
}