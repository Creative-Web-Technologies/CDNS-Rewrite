using System.Globalization;

namespace Cdns.Application.Interfaces;

/// <summary>
/// The time window one ASYCUDA sync cycle reads. The worker computes it once per cycle and
/// every extraction step uses the same window.
/// </summary>
/// <remarks>
/// Held in UTC. ASYCUDA's <c>OP_DATE_TIME</c> columns are Colombo local time, so every Oracle
/// query binds <c>:startDate</c>/<c>:endDate</c> from <see cref="StartColomboText"/> and
/// <see cref="EndColomboText"/>, never from the UTC values.
/// </remarks>
public sealed record SyncWindow(DateTime StartUtc, DateTime EndUtc)
{
    /// <summary>Format the Oracle queries parse with <c>TO_DATE(..., 'YYYY-MM-DD HH24:MI:SS')</c>.</summary>
    public const string OracleDateFormat = "yyyy-MM-dd HH:mm:ss";

    public DateTime StartColombo => SriLankaTime.ToColombo(StartUtc);

    public DateTime EndColombo => SriLankaTime.ToColombo(EndUtc);

    public string StartColomboText => FormatForOracle(StartColombo);

    public string EndColomboText => FormatForOracle(EndColombo);

    /// <summary>
    /// Formats a value as <see cref="OracleDateFormat"/>. Uses the invariant culture so the
    /// ':' separators never follow the host's regional settings.
    /// </summary>
    public static string FormatForOracle(DateTime value) =>
        value.ToString(OracleDateFormat, CultureInfo.InvariantCulture);
}
