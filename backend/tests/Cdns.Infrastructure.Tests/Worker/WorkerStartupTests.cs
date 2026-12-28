using Cdns.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Cdns.Infrastructure.Tests.WorkerHost;

/// <summary>
/// The Worker's real registrations, built as Program.cs builds them. In Development the host checks
/// every registration, so a service that only the API provides stops the Worker from starting.
/// </summary>
public class WorkerStartupTests
{
    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public void Worker_host_builds(string environment)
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
            });

            using var host = builder.AddCdnsWorker().Build();
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
