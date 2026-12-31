using Cdns.Application.DTOs.Sync;
using Cdns.Infrastructure.ExternalServices;
using Cdns.Infrastructure.Sync;
using Cdns.Worker;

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
