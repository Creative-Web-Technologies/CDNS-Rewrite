using Cdns.Application.Feature.Cusdec;
using Cdns.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cdns.Infrastructure.Tests.WorkerHost;

/// <summary>The timer around the run: the interval, the missing secret and errors.</summary>
public class CusDecAutoCompleteWorkerTests
{
    private sealed class FakeService(Func<int, CusDecAutoCompleteResult> run) : ICusDecAutoCompleteService
    {
        public int Runs;
        public Task SetEnabledAsync(long memberId, bool enabled, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<CusDecAutoCompleteResult> RunAsync(long? onlyMemberId = null, CancellationToken ct = default)
        {
            Assert.Null(onlyMemberId);
            return Task.FromResult(run(Interlocked.Increment(ref Runs)));
        }
    }

    private sealed class JobLog : ILogger<CusDecAutoCompleteWorker>
    {
        public readonly List<(LogLevel Level, string Text)> Lines = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> f) =>
            Lines.Add((level, f(state, ex)));
    }

    private static (CusDecAutoCompleteWorker Worker, FakeService Service, JobLog Log) Create(
        string? secret = "secret", string? interval = null, Func<int, CusDecAutoCompleteResult>? run = null)
    {
        var service = new FakeService(run ?? (_ => new CusDecAutoCompleteResult(0, 0)));
        var log = new JobLog();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Cdns:MemberSubscriptionSecret"] = secret,
            [CusDecAutoCompleteWorker.IntervalKey] = interval,
        }).Build();
        var scopes = new ServiceCollection().AddScoped<ICusDecAutoCompleteService>(_ => service)
            .BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        return (new CusDecAutoCompleteWorker(scopes, configuration, log), service, log);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Without_the_secret_it_logs_a_clear_error_and_does_not_run(string? secret)
    {
        var (worker, service, log) = Create(secret);
        await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(0, service.Runs);
        var (level, text) = Assert.Single(log.Lines);
        Assert.Equal(LogLevel.Error, level);
        Assert.Contains("Cdns:MemberSubscriptionSecret", text);
    }

    [Theory]
    [InlineData(null, 5, false)]
    [InlineData("5", 5, false)]
    [InlineData("12", 12, false)]
    [InlineData("0", 5, true)]
    [InlineData("-3", 5, true)]
    [InlineData("soon", 5, true)]
    [InlineData("99999999", 5, true)]
    public void Interval_comes_from_configuration(string? configured, int minutes, bool warns)
    {
        var (worker, _, log) = Create(interval: configured);
        Assert.Equal(TimeSpan.FromMinutes(minutes), worker.Interval());
        Assert.Equal(warns, log.Lines.Any(l => l.Level == LogLevel.Warning));
    }

    [Fact]
    public async Task A_failed_run_is_logged_and_does_not_stop_the_Worker()
    {
        var (worker, service, log) = Create(run: n => n == 1
            ? throw new InvalidOperationException("database down") : new CusDecAutoCompleteResult(3, 0));

        await worker.RunOnceAsync(CancellationToken.None);
        await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(2, service.Runs);
        Assert.Contains(log.Lines, l => l.Level == LogLevel.Error);
        Assert.Contains(log.Lines, l => l.Level == LogLevel.Information && l.Text.Contains("Completed: 3"));
    }

    [Fact]
    public async Task It_runs_when_the_Worker_starts_and_stops_cleanly()
    {
        var (worker, service, log) = Create();
        await worker.StartAsync(CancellationToken.None);
        for (var i = 0; i < 100 && service.Runs == 0; i++) await Task.Delay(20);
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal(1, service.Runs);
        Assert.DoesNotContain(log.Lines, l => l.Level >= LogLevel.Warning);
    }

    [Fact]
    public void It_is_a_separate_job_and_the_shipped_interval_is_five_minutes()
    {
        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.Configuration["ConnectionStrings:Default"] = "Host=placeholder;Database=placeholder";
        builder.AddCdnsWorker();
        var jobs = builder.Services.Where(s => s.ServiceType == typeof(IHostedService)).Select(s => s.ImplementationType).ToList();
        Assert.Contains(typeof(Cdns.Worker.Worker), jobs);
        Assert.Contains(typeof(CusDecAutoCompleteWorker), jobs);

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Cdns.slnx"))) dir = dir.Parent;
        var shipped = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(dir!.FullName, "src", "Cdns.Worker", "appsettings.json")).Build();
        Assert.Equal("5", shipped[CusDecAutoCompleteWorker.IntervalKey]);
    }
}

/// <summary>The job with the Worker's real services on PostgreSQL. The ASYCUDA sync is not started.</summary>
[Collection(ClaimPostgresCollection.Name)]
public class CusDecAutoCompleteWorkerPostgresTests
{
    [ClaimPostgresTheory]
    [InlineData("test-secret", true)]
    [InlineData(null, false)]
    public async Task Worker_services_complete_a_ready_CusDec_only_with_the_secret(string? secret, bool completes)
    {
        var w = new AutoCompleteWorld { Clock = new Cdns.Infrastructure.Services.ColomboBusinessClock() };
        await w.ChangeAsync(async db =>
        {
            foreach (var s in db.MemberSubscriptions.ToList())
            {
                s.ExpiryDate = w.Clock.StartOfToday().AddDays(30);
                s.Key = w.Keys.Generate(s);
            }
            await db.SaveChangesAsync();
        });
        await w.SetAsync(AutoCompleteWorld.Ann, true);
        await w.AddAsync(1, declarant: AutoCompleteWorld.Ann);
        await w.StatusAsync(1);

        var root = Directory.CreateTempSubdirectory("cdns-worker-test-"); // no local appsettings file is read
        try
        {
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
                { EnvironmentName = "Development", ContentRootPath = root.FullName });
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = ClaimPgDatabase.ConnectionString(),
                ["Cdns:MemberSubscriptionSecret"] = secret,
            });
            using var host = builder.AddCdnsWorker().Build();
            await host.Services.GetServices<IHostedService>().OfType<CusDecAutoCompleteWorker>().Single()
                .RunOnceAsync(CancellationToken.None);
        }
        finally
        {
            root.Delete(recursive: true);
        }

        Assert.Equal(completes ? AutoCompleteWorld.Ann : null, (await w.ReadAsync(1)).DeclarantCompletedById);
        Assert.Equal(completes ? 1 : 0, (await w.HistoryAsync()).Count);
    }
}
