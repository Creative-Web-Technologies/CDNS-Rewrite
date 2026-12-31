using Cdns.Application.DTOs.Sync;
using Cdns.Application.Interfaces;
using Cdns.Infrastructure.ExternalServices;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Sync;
using Cdns.Worker;
using Cdns.Worker.Modes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
using WorkerService = Cdns.Worker.Worker;

namespace Cdns.Infrastructure.Tests.Sync;

/// <summary>Sync:OracleCommandTimeoutSeconds and what a step timeout does to a cycle. No Oracle.</summary>
public class OracleCommandTimeoutTests
{
    private static readonly Guid AsycudaSyncAppId = new("3f2a9c1e-6b7d-4e3a-9f0a-5d8c4b1e2a77");
    private static readonly string TestConnectionString =
        Environment.GetEnvironmentVariable("CDNS_TEST_CONNECTION")
        ?? "Host=localhost;Port=5432;Database=cdns_test;Username=postgres;Password=postgres";

    // ---- options ----

    [Fact]
    public void Default_Is600_AndValid()
    {
        var o = new SyncOptions();

        Assert.Equal(600, o.OracleCommandTimeoutSeconds);
        Assert.True(o.IsValid());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Zero_AndNegative_AreInvalid(int seconds) =>
        Assert.False(new SyncOptions { OracleCommandTimeoutSeconds = seconds }.IsValid());

    [Fact]
    public void BindsFromConfiguration()
    {
        var provider = BuildOptions(new() { ["Sync:OracleCommandTimeoutSeconds"] = "45" });

        Assert.Equal(45, provider.GetRequiredService<IOptions<SyncOptions>>().Value.OracleCommandTimeoutSeconds);
    }

    [Fact]
    public void ValidateOnStart_RejectsZero()
    {
        var provider = BuildOptions(new() { ["Sync:OracleCommandTimeoutSeconds"] = "0" });

        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<SyncOptions>>().Value);
    }

    [Fact]
    public void ShippedAppsettings_SetsTheDefault()
    {
        string? path = null;
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && path is null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Cdns.Worker", "appsettings.json");
            if (File.Exists(candidate))
            {
                path = candidate;
            }

            dir = dir.Parent;
        }

        Assert.True(path is not null, "Could not find src/Cdns.Worker/appsettings.json above the test output folder.");

        var cfg = new ConfigurationBuilder().AddJsonFile(path!).Build();
        Assert.Equal("600", cfg["Sync:OracleCommandTimeoutSeconds"]);
    }

    private static ServiceProvider BuildOptions(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        SyncOptions.Register(services, configuration);
        return services.BuildServiceProvider();
    }

    // ---- the service reads the same key (service, --smoke and --backfill all build it from IConfiguration) ----

    private static AsycudaSyncService BuildService(string? timeout)
    {
        var values = new Dictionary<string, string?> { ["ConnectionStrings:AsycudaDb"] = "Data Source=unused" };
        if (timeout is not null)
        {
            values["Sync:OracleCommandTimeoutSeconds"] = timeout;
        }
        return new AsycudaSyncService(new ConfigurationBuilder().AddInMemoryCollection(values).Build(), NullLogger<AsycudaSyncService>.Instance);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("30")]
    public void Service_AcceptsMissingOrPositiveTimeout(string? timeout) => Assert.NotNull(BuildService(timeout));

    [Theory]
    [InlineData("0")]
    [InlineData("-3")]
    [InlineData("abc")]
    public void Service_RejectsBadTimeout(string timeout) =>
        Assert.Throws<InvalidOperationException>(() => BuildService(timeout));

    // ---- the exception ----

    [Fact]
    public void Message_NamesStepPageAndSeconds()
    {
        var ex = new AsycudaStepTimeoutException("CusDecInspection", 3, 600, new TimeoutException());

        Assert.Equal("CusDecInspection page 3 timed out after 600s", ex.Message);
        Assert.Equal(("CusDecInspection", 3, 600), (ex.Step, ex.Page, ex.TimeoutSeconds));
    }

    [Fact]
    public void IsTimeout_TimeoutAndForeignCancellation_YesButShutdownNo()
    {
        Assert.True(AsycudaStepTimeoutException.IsTimeout(new TimeoutException(), CancellationToken.None));
        Assert.True(AsycudaStepTimeoutException.IsTimeout(new OperationCanceledException(), CancellationToken.None));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.False(AsycudaStepTimeoutException.IsTimeout(new OperationCanceledException(), cts.Token)); // shutdown
        Assert.False(AsycudaStepTimeoutException.IsTimeout(new InvalidOperationException(), CancellationToken.None));
    }

    [Fact]
    public void SmokeLine_ForTimeout_IsFailedWithMessage_AndExitCodeIsOne()
    {
        var failed = new SmokeStepResult("CusDecInspection", 0, 0, Array.Empty<string>(), TimeSpan.FromSeconds(600), null,
            new AsycudaStepTimeoutException("CusDecInspection", 3, 600, new TimeoutException()));

        Assert.Equal("CusDecInspection | FAILED: CusDecInspection page 3 timed out after 600s", SmokeReport.FormatLine(failed));
        Assert.Equal(1, SmokeReport.ExitCode(new[] { failed }));
    }

    // ---- cycle behaviour (real Worker + cdns_test, fake Oracle) ----

    [Fact]
    public async Task Timeout_FailsTheCycle_KeepsWatermark_AndTheNextCycleSucceeds()
    {
        var previousRunTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var fake = new TimeoutOnceService();
        using var provider = BuildProvider(fake);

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
                AppName = "AsycudaCusDecSync",
                LastRunDateTime = previousRunTime,
                IsSuccess = true,
            });
            await db.SaveChangesAsync();
        }

        // State of the app-detail row at the start of the second cycle = what cycle 1 saved.
        (bool IsSuccess, DateTimeOffset? Last, string? Errors) afterFailure = default;
        fake.OnSecondInspectionCall = async () =>
        {
            using var s = provider.CreateScope();
            var d = await s.ServiceProvider.GetRequiredService<CdnsDbContext>().TaskScheduleAppDetails
                .AsNoTracking().FirstAsync(a => a.AppId == AsycudaSyncAppId);
            afterFailure = (d.IsSuccess, d.LastRunDateTime, d.Errors);
        };

        var worker = new WorkerService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new SyncOptions { Enabled = true, Interval = TimeSpan.FromSeconds(1) }),
            provider.GetRequiredService<ILogger<WorkerService>>());

        await worker.StartAsync(CancellationToken.None);
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < deadline)
            {
                using var s = provider.CreateScope();
                var d = await s.ServiceProvider.GetRequiredService<CdnsDbContext>().TaskScheduleAppDetails
                    .AsNoTracking().FirstAsync(a => a.AppId == AsycudaSyncAppId);
                if (d.IsSuccess && d.LastRunDateTime > previousRunTime)
                {
                    break;
                }
                await Task.Delay(200);
            }
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        // Cycle 1: failed, watermark untouched, error names step, page and seconds, later steps did not run.
        Assert.False(afterFailure.IsSuccess);
        Assert.Equal(previousRunTime, afterFailure.Last);
        Assert.Contains("CusDecInspection page 3 timed out after 600s", afterFailure.Errors);
        Assert.Equal(0, fake.SectionTabCallsBeforeSecondInspection);

        // Cycle 2: ran every step normally and advanced the watermark.
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
            var d = await db.TaskScheduleAppDetails.FirstAsync(a => a.AppId == AsycudaSyncAppId);
            Assert.True(d.IsSuccess);
            Assert.True(d.LastRunDateTime > previousRunTime);
            Assert.Null(d.Errors);
            db.TaskScheduleAppDetails.Remove(d);
            await db.SaveChangesAsync();
        }
    }

    private static ServiceProvider BuildProvider(IAsycudaSyncService fake)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Default"] = TestConnectionString })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration, new Env());
        services.AddScoped(_ => fake);
        return services.BuildServiceProvider();
    }

    private sealed class Env : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Cdns.Infrastructure.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    /// <summary>All steps return nothing; the first CusDecInspection call throws a step timeout.</summary>
    private sealed class TimeoutOnceService : IAsycudaSyncService
    {
        private int _inspectionCalls;
        private int _sectionTabCalls;
        public int SectionTabCallsBeforeSecondInspection { get; private set; }
        public Func<Task>? OnSecondInspectionCall { get; set; }

        private static Task<SyncExtract<T>> Empty<T>() => Task.FromResult(SyncExtract<T>.Empty);

        public Task<SyncExtract<CusDecSyncRow>> GetChangedCusDecsAsync(SyncWindow w, CancellationToken ct) => Empty<CusDecSyncRow>();
        public Task<SyncExtract<CusDecItemSyncRow>> GetChangedCusDecItemsAsync(SyncWindow w, CancellationToken ct) => Empty<CusDecItemSyncRow>();
        public Task<SyncExtract<CusDecContainerSyncRow>> GetChangedCusDecContainersAsync(SyncWindow w, CancellationToken ct) => Empty<CusDecContainerSyncRow>();
        public Task<SyncExtract<CusDecContainerSyncRow>> GetChangedDispatchCusDecContainersAsync(SyncWindow w, CancellationToken ct) => Empty<CusDecContainerSyncRow>();
        public Task<SyncExtract<CusDecContainerStatusSyncRow>> GetChangedCusDecContainerStatusesAsync(SyncWindow w, CancellationToken ct) => Empty<CusDecContainerStatusSyncRow>();
        public Task<SyncExtract<CusDecStatusSyncRow>> GetChangedCusDecStatusesAsync(SyncWindow w, CancellationToken ct) => Empty<CusDecStatusSyncRow>();
        public Task<SyncExtract<CusDecStatusSyncRow>> GetChangedCusDecExitNotesAsync(SyncWindow w, CancellationToken ct) => Empty<CusDecStatusSyncRow>();
        public Task<SyncExtract<CusDecInspectStatusSyncRow>> GetChangedCusDecInspectStatusesAsync(SyncWindow w, CancellationToken ct) => Empty<CusDecInspectStatusSyncRow>();
        public Task<SyncExtract<CusDecTaxSyncRow>> GetChangedCusDecTaxesAsync(SyncWindow w, CancellationToken ct) => Empty<CusDecTaxSyncRow>();

        public async Task<SyncExtract<CusDecInspectionSyncRow>> GetChangedCusDecInspectionsAsync(SyncWindow w, CancellationToken ct)
        {
            var call = Interlocked.Increment(ref _inspectionCalls);
            if (call == 1)
            {
                throw new AsycudaStepTimeoutException(SyncStepNames.CusDecInspection, 3, 600, new TimeoutException());
            }

            if (call == 2)
            {
                SectionTabCallsBeforeSecondInspection = _sectionTabCalls;
                if (OnSecondInspectionCall is not null)
                {
                    await OnSecondInspectionCall();
                }
            }

            return SyncExtract<CusDecInspectionSyncRow>.Empty;
        }

        public Task<SyncExtract<CusDecInspectionSectionTabSyncRow>> GetChangedCusDecInspectionSectionTabsAsync(SyncWindow w, CancellationToken ct)
        {
            Interlocked.Increment(ref _sectionTabCalls);
            return Empty<CusDecInspectionSectionTabSyncRow>();
        }

        public async IAsyncEnumerable<IReadOnlyList<CusDecPaymentSummarySyncRow>> ReadPaymentSummaryBatchesAsync(
            int batchSize, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            await Task.CompletedTask;
            yield break;
        }
    }
}
