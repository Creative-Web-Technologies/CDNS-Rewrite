using Cdns.Application.Interfaces;
using Cdns.Infrastructure;

namespace Cdns.Worker;

/// <summary>The Worker's jobs and services, shared by Program.cs and the startup test.</summary>
public static class WorkerSetup
{
    public static HostApplicationBuilder AddCdnsWorker(this HostApplicationBuilder builder)
    {
        builder.Services.AddHostedService<Worker>();
        builder.Services.AddHostedService<CusDecAutoCompleteWorker>();
        builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);

        // The API registers these two itself. The Worker has no request and no signed-in member,
        // but without them it cannot start in Development, where the host checks every service.
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<ICurrentUser, NoCurrentUser>();
        return builder;
    }
}
