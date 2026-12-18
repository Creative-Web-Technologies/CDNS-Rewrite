using Oracle.ManagedDataAccess.Client;

namespace Cdns.Infrastructure.ExternalServices;

/// <summary>
/// An Oracle extraction command ran past <c>Sync:OracleCommandTimeoutSeconds</c>. It is a hard
/// failure of the step, not a skipped row: it propagates out of the extraction so the cycle
/// fails, the watermark does not advance, and the next cycle re-reads the same window.
/// </summary>
public sealed class AsycudaStepTimeoutException(string step, int page, int timeoutSeconds, Exception inner)
    : Exception($"{step} page {page} timed out after {timeoutSeconds}s", inner)
{
    public string Step { get; } = step;
    public int Page { get; } = page;
    public int TimeoutSeconds { get; } = timeoutSeconds;

    /// <summary>ORA-01013: "user requested cancel of current operation", what a command timeout raises.</summary>
    private const int OracleCancelledNumber = 1013;

    /// <summary>
    /// True for an Oracle command timeout (ORA-01013), a <see cref="TimeoutException"/>, or a
    /// cancellation that did NOT come from <paramref name="callerToken"/> (a shutdown request is
    /// not a timeout and must stay a plain cancellation).
    /// </summary>
    public static bool IsTimeout(Exception ex, CancellationToken callerToken)
    {
        if (callerToken.IsCancellationRequested)
        {
            return false;
        }

        return ex is TimeoutException
            || ex is OperationCanceledException
            || ex is OracleException { Number: OracleCancelledNumber };
    }
}
