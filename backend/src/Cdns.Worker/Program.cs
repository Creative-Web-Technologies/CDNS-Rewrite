using Cdns.Application.DTOs.Sync;
using Cdns.Infrastructure;
using Cdns.Infrastructure.ExternalServices;
using Cdns.Infrastructure.Sync;
using Cdns.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.ConfigureContainer(new DefaultServiceProviderFactory(
    new ServiceProviderOptions { ValidateOnBuild = false, ValidateScopes = true }));

builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);

// Manual one-off eReg sync (testing / manual re-run on the server):
//   dotnet run --project src/Cdns.Worker -- --ereg-sync-once
// Runs ONLY the eReg sync (no ASYCUDA job), then exits: 0 = succeeded, 1 = not.
if (args.Contains("--ereg-sync-once"))
{
    using var onceHost = builder.Build();
    using var scope = onceHost.Services.CreateScope();
    var runner = scope.ServiceProvider.GetRequiredService<EregSyncRunner>();
    var result = await runner.RunAsync(CancellationToken.None);
    return result.Status == EregSyncRunStatus.Succeeded ? 0 : 1;
}

builder.Services.AddHostedService<Worker>(); // ASYCUDA CusDec sync

if (builder.Configuration.GetValue<bool>($"{EregSyncOptions.SectionName}:Enabled"))
    builder.Services.AddHostedService<EregSyncWorker>();

var host = builder.Build();
host.Run();
return 0;