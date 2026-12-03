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
}