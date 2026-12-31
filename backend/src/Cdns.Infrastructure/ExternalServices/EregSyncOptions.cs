namespace Cdns.Infrastructure.ExternalServices;

/// <summary>Settings for the eReg sync, from the "EregSync" config section.</summary>
public sealed class EregSyncOptions
{
    public const string SectionName = "EregSync";

    /// "Fake" (local dev/tests) or "MariaDb" (Customs server).
    public string Source { get; set; } = "Fake";

    /// eReg MariaDB connection. Never commit it: user-secrets / environment only.
    public string? ConnectionString { get; set; }

    /// Rows per page when reading eReg.
    public int PageSize { get; set; } = 1000;

    /// Turns the every-N-minutes job on. Off by default so nobody syncs by accident.
    public bool Enabled { get; set; } = false;

    /// Minutes between scheduled runs (legacy ran every ~10 minutes).
    public int IntervalMinutes { get; set; } = 10;
}