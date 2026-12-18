namespace Cdns.Infrastructure.ExternalServices;

/// <summary>
/// TIN rules applied when mapping an ASYCUDA declaration (SAD_GENERAL_SEGMENT) to a CusDec row.
/// </summary>
public static class CusDecTinRules
{
    /// <summary>
    /// Picks the TIN stored as <c>ConsigneeTinNumber</c>. Copies legacy exactly
    /// (cdnsmaster <c>DataSyncService.cs</c> 312-321): take <c>Consignee_TIN</c> if it is
    /// non-empty, then OVERWRITE it with <c>Exporter_TIN</c> whenever that is non-empty.
    /// So the exporter TIN wins when both are present; this is not a fallback.
    /// </summary>
    /// <remarks>
    /// Null and empty are treated alike, because legacy read both through
    /// <c>DataRow[...].ToString()</c>, which turns DB NULL into "". Values are not trimmed:
    /// a whitespace-only TIN counts as present, as it did in legacy
    /// (<c>string.IsNullOrEmpty</c>, not <c>IsNullOrWhiteSpace</c>).
    /// Returns null when neither TIN is present (legacy left the property unset).
    /// </remarks>
    public static string? ResolveConsigneeTin(string? consigneeTin, string? exporterTin)
    {
        string? result = null;

        if (!string.IsNullOrEmpty(consigneeTin))
        {
            result = consigneeTin;
        }

        if (!string.IsNullOrEmpty(exporterTin))
        {
            result = exporterTin;
        }

        return result;
    }
}
