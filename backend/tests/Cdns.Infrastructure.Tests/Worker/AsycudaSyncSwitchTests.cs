using Cdns.Application.Interfaces;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Sync;
using Cdns.Worker;
using Cdns.Worker.Modes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Cdns.Infrastructure.Tests.WorkerHost;

/// <summary>
/// The Sync:Enabled switch, and the registrations of the service and of --smoke/--backfill.
/// Hosts are built but never started; no Oracle and no Postgres is opened.
/// </summary>
public class AsycudaSyncSwitchTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("false", false)]
    [InlineData("true", true)]
    public void Enabled_is_off_unless_set_to_true(string? value, bool expected)
    {
        using var host = BuildHost("Production", b => b.AddCdnsWorker(), new() { ["Sync:Enabled"] = value });

        Assert.Equal(expected, host.Services.GetRequiredService<IOptions<SyncOptions>>().Value.Enabled);
    }

    [Fact]
    public void Shipped_appsettings_has_the_sync_off()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "Cdns.Worker", "appsettings.json")))
            dir = dir.Parent;
        Assert.NotNull(dir);

        var shipped = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(dir.FullName, "src", "Cdns.Worker", "appsettings.json")).Build();

        Assert.Equal("False", shipped["Sync:Enabled"], ignoreCase: true);
    }

    [Fact]
    public async Task Cusdec_worker_does_nothing_and_logs_once_when_off()
    {
        var logger = new ListLogger<Cdns.Worker.Worker>();
        await AssertOffAsync(new Cdns.Worker.Worker(new NoScopes(), Off(), logger), logger.Messages);
    }

    [Fact]
    public async Task Payment_summary_worker_does_nothing_and_logs_once_when_off()
    {
        var logger = new ListLogger<PaymentSummaryWorker>();
        await AssertOffAsync(new PaymentSummaryWorker(new NoScopes(), Off(), logger), logger.Messages);
    }

    [Theory]
    [InlineData("Development", "false")]
    [InlineData("Development", "true")]
    [InlineData("Production", "false")]
    [InlineData("Production", "true")]
    public void Service_registers_each_job_once_and_the_switch_leaves_the_others_alone(string environment, string enabled)
    {
        using var host = BuildHost(environment, b => b.AddCdnsWorker().AddEregSyncJob(),
            new() { ["Sync:Enabled"] = enabled, ["EregSync:Enabled"] = "true" });

        var jobs = host.Services.GetServices<IHostedService>().ToList();
        Assert.Single(jobs.OfType<Cdns.Worker.Worker>());
        Assert.Single(jobs.OfType<PaymentSummaryWorker>());
        Assert.Single(jobs.OfType<CusDecAutoCompleteWorker>());
        Assert.Single(jobs.OfType<EregSyncWorker>());
    }

    [Theory]
    [InlineData("Development", "Fake")]
    [InlineData("Production", "MariaDb")]
    public void Ereg_sync_once_can_be_resolved(string environment, string source)
    {
        using var host = BuildHost(environment, b => b.AddCdnsWorker(), new() { ["EregSync:Source"] = source });
        using var scope = host.Services.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<EregSyncRunner>());
        Assert.Equal(WorkerMode.Service, WorkerCommandLine.Parse(["--ereg-sync-once"]).Mode);
        Assert.Null(WorkerCommandLine.Parse(["--ereg-sync-once"]).Error);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public void Backfill_host_builds_without_jobs_while_the_sync_is_off(string environment)
    {
        using var host = BuildHost(environment, b => b.AddOneShotMode(WorkerMode.Backfill),
            new() { ["Sync:Enabled"] = "false" });
        using var scope = host.Services.CreateScope();

        Assert.Empty(host.Services.GetServices<IHostedService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<SyncCycleRunner>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<CdnsDbContext>());
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public void Smoke_host_builds_with_only_the_oracle_service(string environment)
    {
        using var host = BuildHost(environment, b => b.AddOneShotMode(WorkerMode.Smoke),
            new() { ["Sync:Enabled"] = "false" });
        using var scope = host.Services.CreateScope();

        Assert.Empty(host.Services.GetServices<IHostedService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAsycudaSyncService>());
        Assert.Null(scope.ServiceProvider.GetService<CdnsDbContext>());
    }

    private static IHost BuildHost(
        string environment, Action<HostApplicationBuilder> register, Dictionary<string, string?>? settings = null)
    {
        // An empty content root: no local appsettings file is read.
        var root = Directory.CreateTempSubdirectory("cdns-worker-test-");
        try
        {
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
            {
                EnvironmentName = environment,
                ContentRootPath = root.FullName,
            });
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = "Host=placeholder;Database=placeholder",
                ["ConnectionStrings:AsycudaDb"] = "Data Source=placeholder",
            });
            builder.Configuration.AddInMemoryCollection(settings ?? []);
            register(builder);
            return builder.Build();
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static IOptions<SyncOptions> Off() =>
        Options.Create(new SyncOptions { PaymentSummaryInitialDelay = TimeSpan.Zero });

    private static async Task AssertOffAsync(BackgroundService worker, List<string> messages)
    {
        await worker.StartAsync(CancellationToken.None);
        await worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5)); // ends by itself, without a stop
        await worker.StopAsync(CancellationToken.None);

        Assert.Contains("Sync:Enabled is false", Assert.Single(messages));
    }

    /// <summary>Fails the test if a worker that is off asks for any service.</summary>
    private sealed class NoScopes : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => throw new InvalidOperationException("The sync is off.");
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }
}
