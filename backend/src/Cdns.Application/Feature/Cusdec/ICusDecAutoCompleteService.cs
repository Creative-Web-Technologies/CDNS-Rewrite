namespace Cdns.Application.Feature.Cusdec;

/// <summary>
/// Automatic CusDec completion: the member's setting, and the run that completes the CusDecs of
/// members who have it on. The run is not tied to a request; the Worker starts it.
/// </summary>
public interface ICusDecAutoCompleteService
{
    /// <summary>
    /// Turns the setting on or off. Turning it on leaves the member's open CusDecs that are
    /// already finished for the member to complete. No change when it already has that value.
    /// </summary>
    Task SetEnabledAsync(long memberId, bool enabled, CancellationToken ct = default);

    /// <summary>Completes every CusDec side that is ready, for all members or for one.</summary>
    Task<CusDecAutoCompleteResult> RunAsync(long? onlyMemberId = null, CancellationToken ct = default);
}

/// <param name="Completed">Sides completed by this run.</param>
/// <param name="Failed">Sides skipped because of an error. Each is in the log by CusDec id.</param>
public sealed record CusDecAutoCompleteResult(int Completed, int Failed);
