namespace Cdns.Worker;

/// <summary>
/// The on/off switch and timing for the two ASYCUDA sync workers, bound from the "Sync"
/// configuration section (appsettings.json). A missing timing key keeps the default below; a
/// missing Enabled means off. Timings are TimeSpans, written "d.hh:mm:ss" or
/// "hh:mm:ss" in JSON (e.g. "00:10:00" is 10 minutes, "1.02:00:00" is 26 hours).
/// </summary>
public sealed class SyncOptions
{
    public const string SectionName = "Sync";

    /// <summary>
    /// Turns the two scheduled ASYCUDA jobs (<see cref="Worker"/> and <see cref="PaymentSummaryWorker"/>)
    /// on. Off by default so nobody syncs by accident. It does not affect --smoke or --backfill.
    /// </summary>
    public bool Enabled { get; set; } = false;

    /// <summary>How long <see cref="Worker"/> waits after a cycle before starting the next.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How far before the watermark each <see cref="Worker"/> cycle starts reading. Every sync
    /// function is an idempotent upsert, so re-reading rows is harmless, and the overlap absorbs
    /// Oracle rows that commit late or whose OP_DATE_TIME is earlier than when they became
    /// visible. Legacy re-read 26 hours on EVERY run (DataSyncService.GetLastSyncDate returns
    /// lastRunDateTime.AddHours(-26)); 3 hours keeps a margin without re-reading a day each cycle.
    /// </summary>
    public TimeSpan Overlap { get; set; } = TimeSpan.FromHours(3);

    /// <summary>Where <see cref="Worker"/>'s window starts when there is no watermark yet.</summary>
    public TimeSpan FirstRunLookback { get; set; } = TimeSpan.FromHours(26);

    /// <summary>How long <see cref="PaymentSummaryWorker"/> waits after a cycle before the next.</summary>
    public TimeSpan PaymentSummaryInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// How long <see cref="PaymentSummaryWorker"/> waits before its FIRST cycle after the host
    /// starts, so its full-history Oracle aggregate does not run at the same moment as
    /// <see cref="Worker"/>'s first cycle on every restart. Zero runs it immediately.
    /// </summary>
    public TimeSpan PaymentSummaryInitialDelay { get; set; } = DefaultPaymentSummaryInitialDelay;

    /// <summary>Default for <see cref="PaymentSummaryInitialDelay"/>: 10 minutes.</summary>
    public static readonly TimeSpan DefaultPaymentSummaryInitialDelay = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Timeout, in seconds, of every windowed Oracle extraction command (all 11 steps, per page).
    /// A command that runs longer fails its step with an exception naming step, page and seconds,
    /// so the cycle fails and the watermark stays put. The slowest real step is about 190 s per
    /// 24 h window. Not used by PaymentSummary, which has its own 900 s timeout.
    /// </summary>
    public int OracleCommandTimeoutSeconds { get; set; } = Cdns.Infrastructure.ExternalServices.AsycudaSyncService.DefaultCommandTimeoutSeconds;

    /// <summary>
    /// Intervals and the lookback must be positive (a zero interval would loop against Oracle
    /// with no pause); the overlap and the initial delay must not be negative.
    /// </summary>
    public bool IsValid() =>
        Interval > TimeSpan.Zero
        && PaymentSummaryInterval > TimeSpan.Zero
        && FirstRunLookback > TimeSpan.Zero
        && Overlap >= TimeSpan.Zero
        && PaymentSummaryInitialDelay >= TimeSpan.Zero
        && OracleCommandTimeoutSeconds > 0;

    /// <summary>
    /// Binds <see cref="SyncOptions"/> to the "Sync" section and validates it when the host
    /// starts, so a bad value stops startup instead of looping against Oracle with no pause.
    /// </summary>
    public static IServiceCollection Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SyncOptions>()
            .Bind(configuration.GetSection(SectionName))
            .Validate(o => o.IsValid(),
                "Sync: Interval, PaymentSummaryInterval, FirstRunLookback and OracleCommandTimeoutSeconds must be positive; "
                + "Overlap and PaymentSummaryInitialDelay must not be negative.")
            .ValidateOnStart();
        return services;
    }
}
