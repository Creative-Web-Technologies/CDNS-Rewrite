using Cdns.Application.Interfaces;
using Cdns.Infrastructure;
using Cdns.Infrastructure.ExternalServices;
using Cdns.Worker.Modes;

namespace Cdns.Worker;

/// <summary>The Worker's jobs and services, shared by Program.cs and the startup test.</summary>
public static class WorkerSetup
{
    public static HostApplicationBuilder AddCdnsWorker(this HostApplicationBuilder builder)
    {
        // Timing and the on/off switch for the two ASYCUDA jobs, validated at startup. Both are
        // always registered; with Sync:Enabled false they log that they are off and do nothing.
        SyncOptions.Register(builder.Services, builder.Configuration);
        builder.Services.AddHostedService<Worker>();
        builder.Services.AddHostedService<PaymentSummaryWorker>();
        builder.Services.AddHostedService<CusDecAutoCompleteWorker>();
        return builder.AddWorkerServices();
    }

    /// <summary>
    /// The services for --smoke or --backfill, and no hosted services. Sync:Enabled is not read:
    /// these modes are started by hand.
    /// </summary>
    internal static HostApplicationBuilder AddOneShotMode(this HostApplicationBuilder builder, WorkerMode mode)
    {
        // Keep the printed lines readable: only warnings and errors from logging (e.g. a row that
        // failed to map) in these modes. Added last, so it wins over appsettings.
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Logging:LogLevel:Default"] = "Warning",
        });

        if (mode != WorkerMode.Smoke)
            return builder.AddWorkerServices();

        // The per-step line already lists skipped keys and the first error message, so silence
        // the per-row warnings (each carried a full stack trace) from the extraction service.
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Logging:LogLevel:Cdns.Infrastructure.ExternalServices.AsycudaSyncService"] = "Error",
        });

        // Only the Oracle extraction service: no AddInfrastructure, so no DbContext exists and
        // ConnectionStrings:Default is not needed.
        builder.Services.AddScoped<IAsycudaSyncService, AsycudaSyncService>();
        return builder;
    }

    private static HostApplicationBuilder AddWorkerServices(this HostApplicationBuilder builder)
    {
        builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);

        // The API registers these two itself. The Worker has no request and no signed-in member,
        // but without them it cannot start in Development, where the host checks every service.
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<ICurrentUser, NoCurrentUser>();
        return builder;
    }
}
