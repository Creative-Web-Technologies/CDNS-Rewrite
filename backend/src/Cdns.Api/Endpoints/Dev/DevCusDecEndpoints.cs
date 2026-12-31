using Cdns.Application.Feature.Cusdec;
using Cdns.Application.Interfaces;

namespace Cdns.Api.Endpoints.Dev;

/// <summary>Development-only CusDec endpoints. See <see cref="DevEndpoints"/>.</summary>
public static class DevCusDecEndpoints
{
    public static IEndpointRouteBuilder MapDevCusDecEndpoints(this IEndpointRouteBuilder app)
    {
        // Runs automatic completion now, for the signed-in member only, without the Worker.
        app.MapPost("/api/dev/cusdecs/auto-complete", async (
                ICurrentUser user, ICusDecAutoCompleteService autoComplete, CancellationToken ct) =>
            Results.Ok(await autoComplete.RunAsync(user.MemberId, ct)))
            .RequireAuthorization("MemberOrMaster");

        return app;
    }
}
