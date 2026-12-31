using Cdns.Application.DTOs.Sync;
using Cdns.Application.Interfaces;
using Cdns.Infrastructure.ExternalServices;
using Cdns.Infrastructure.Sync;
using Cdns.Worker;
using Cdns.Worker.Modes;

var commandLine = WorkerCommandLine.Parse(args);
if (commandLine.Error is not null)
{
    Console.Error.WriteLine(commandLine.Error);
    Console.Error.WriteLine(WorkerCommandLine.Usage);
    return 2;
}

if (commandLine.Mode is WorkerMode.Smoke or WorkerMode.Backfill)
{
    return await RunOneShotModeAsync(commandLine);
}

var builder = Host.CreateApplicationBuilder(args);
builder.AddCdnsWorker();

// Manual one-off eReg sync (testing / manual re-run on the server):
//   dotnet run --project src/Cdns.Worker -- --ereg-sync-once
// The host is built but never started, so no background job runs. Exit code: 0 = succeeded, 1 = not.
if (args.Contains("--ereg-sync-once"))
{
    using var onceHost = builder.Build();
    using var scope = onceHost.Services.CreateScope();
    var runner = scope.ServiceProvider.GetRequiredService<EregSyncRunner>();
    var result = await runner.RunAsync(CancellationToken.None);
    return result.Status == EregSyncRunStatus.Succeeded ? 0 : 1;
}

builder.AddEregSyncJob();

var host = builder.Build();
host.Run();
return 0;

// --smoke and --backfill: build a host for configuration (appsettings, user secrets in
// Development, environment variables) and logging, but register no hosted services and never
// start the host. Their own arguments are not passed to the host, because the parser already
// rejected anything it does not know.
static async Task<int> RunOneShotModeAsync(WorkerCommandLine commandLine)
{
    var builder = Host.CreateApplicationBuilder();
    builder.AddOneShotMode(commandLine.Mode);

    using var host = builder.Build();
    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        cts.Cancel();
    };

    try
    {
        if (commandLine.Mode == WorkerMode.Smoke)
        {
            using var scope = host.Services.CreateScope();
            var asycuda = scope.ServiceProvider.GetRequiredService<IAsycudaSyncService>();
            return await new SmokeRunner(asycuda, Console.Out)
                .RunAsync(commandLine.Smoke!, DateTime.UtcNow, cts.Token);
        }

        var scopeFactory = host.Services.GetRequiredService<IServiceScopeFactory>();
        return await new BackfillRunner(scopeFactory, Console.Out).RunAsync(commandLine.Backfill!, cts.Token);
    }
    catch (OperationCanceledException) when (cts.IsCancellationRequested)
    {
        Console.Error.WriteLine("Cancelled.");
        return 1;
    }
    catch (Exception ex)
    {
        // E.g. a missing AsycudaDb or Default connection string, or Postgres unreachable.
        Console.Error.WriteLine(ex);
        return 1;
    }
}

namespace Cdns.Worker
{
    /// <summary>The scheduled eReg sync, shared by Program.cs and the startup test.</summary>
    internal static class EregSyncJobSetup
    {
        /// <summary>Off unless EregSync:Enabled is true.</summary>
        public static HostApplicationBuilder AddEregSyncJob(this HostApplicationBuilder builder)
        {
            if (builder.Configuration.GetValue<bool>($"{EregSyncOptions.SectionName}:Enabled"))
                builder.Services.AddHostedService<EregSyncWorker>();
            return builder;
        }
    }
}
