using Cdns.Application.Interfaces;
using Cdns.Infrastructure;
using Cdns.Infrastructure.ExternalServices;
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

// Normal service: unchanged.
var builder = Host.CreateApplicationBuilder(args);

// Timing for both sync workers, from the "Sync" section (see SyncOptions), validated at startup.
SyncOptions.Register(builder.Services, builder.Configuration);

builder.Services.AddHostedService<Worker>();
builder.Services.AddHostedService<PaymentSummaryWorker>();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);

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

    // Keep the printed lines readable: only warnings and errors from logging (e.g. a row that
    // failed to map) in these modes. Added last, so it wins over appsettings.
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Logging:LogLevel:Default"] = "Warning",
    });

    if (commandLine.Mode == WorkerMode.Smoke)
    {
        // The per-step line already lists skipped keys and the first error message, so silence
        // the per-row warnings (each carried a full stack trace) from the extraction service.
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Logging:LogLevel:Cdns.Infrastructure.ExternalServices.AsycudaSyncService"] = "Error",
        });

        // Only the Oracle extraction service: no AddInfrastructure, so no DbContext exists and
        // ConnectionStrings:Default is not needed.
        builder.Services.AddScoped<IAsycudaSyncService, AsycudaSyncService>();
    }
    else
    {
        builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);
    }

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
