namespace Cdns.Api.Endpoints.Dev;

/// <summary>The one place the /api/dev endpoints are mapped. Outside Development none of them exists.</summary>
public static class DevEndpoints
{
    public static WebApplication MapDevEndpoints(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment()) return app;

        app.MapDevSubscriptionEndpoints();
        app.MapDevCusDecEndpoints();
        return app;
    }
}
