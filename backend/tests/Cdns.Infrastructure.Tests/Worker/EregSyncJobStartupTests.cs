using Cdns.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Cdns.Infrastructure.Tests.WorkerHost;

/// <summary>
/// The Worker's registrations as Program.cs makes them, with the scheduled eReg sync on and off.
/// The host is built but never started, so no job runs and no database is opened.
/// </summary>
public class EregSyncJobStartupTests
{
    [Theory]
    [InlineData("Development", null, 0)]
    [InlineData("Development", "false", 0)]
    [InlineData("Development", "true", 1)]
    [InlineData("Production", null, 0)]
    [InlineData("Production", "false", 0)]
    [InlineData("Production", "true", 1)]
    public void Worker_host_builds_and_runs_the_sync_only_when_enabled(string environment, string? enabled, int expected)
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
                ["EregSync:Enabled"] = enabled,
            });

            using var host = builder.AddCdnsWorker().AddEregSyncJob().Build();

            var jobs = host.Services.GetServices<IHostedService>().ToList();
            Assert.Equal(expected, jobs.OfType<EregSyncWorker>().Count());
            Assert.Single(jobs.OfType<Cdns.Worker.Worker>()); // ASYCUDA, never registered twice
            Assert.Single(jobs.OfType<CusDecAutoCompleteWorker>());
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
