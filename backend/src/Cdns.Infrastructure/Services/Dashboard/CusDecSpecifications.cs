using Cdns.Infrastructure.Persistence;

namespace Cdns.Infrastructure.Services.Dashboard;

/// <summary>
/// Reusable CusDec query helpers used by the member status card.
/// </summary>
internal static class CusDecSpecifications
{
    internal const string RawCancelledStatus = "Cancelled";
    private const string MappedCancelledLower = "cancelled"; // ToLower() target — works on InMemory + Npgsql

    /// <summary>
    /// Returns an IQueryable of CusDecIds that are cancelled by either:
    ///   (a) a raw status value of exactly 'Cancelled' in cus_dec_statuses or
    ///       cus_dec_inspect_statuses, or
    ///   (b) a CDNS-mapped label of 'Cancelled' (case-insensitive) at the winning
    ///       mapping level: office-specific mapping (matching the CusDec's OfficeCode)
    ///       wins over the default (null/empty OfficeCode). At the winning level, if
    ///       ANY mapping row maps to 'Cancelled' the status is cancelled.
    ///       Hidden rows (IsShow = false) are included.
    /// The whole expression translates to SQL — do not materialise it before use.
    /// </summary>
    internal static IQueryable<long> CancelledCusDecIds(CdnsDbContext db) =>
        // (a) raw 'Cancelled' (case-insensitive) in cus_dec_statuses
        db.CusDecStatuses
            .Where(s => s.CusDecId.HasValue && s.Status != null && s.Status.ToLower() == MappedCancelledLower)
            .Select(s => s.CusDecId!.Value)
        .Union(
            // (a) raw 'Cancelled' (case-insensitive) in cus_dec_inspect_statuses
            db.CusDecInspectStatuses
                .Where(s => s.CusDecId.HasValue && s.Status != null && s.Status.ToLower() == MappedCancelledLower)
                .Select(s => s.CusDecId!.Value))
        .Union(
            // (b) mapped 'Cancelled' via cus_dec_statuses
            db.CusDecStatuses
                .Where(s => s.CusDecId.HasValue)
                .Join(db.CusDecs, s => s.CusDecId!.Value, c => c.CusDecId,
                    (s, c) => new { CusDecId = s.CusDecId!.Value, s.Status, c.OfficeCode })
                .Where(x => db.CusDecStatusMappings.Any(m =>
                    m.AsycudaStatus == x.Status &&
                    m.CdnsStatus != null &&
                    m.CdnsStatus.ToLower() == MappedCancelledLower &&
                    (
                        // office-specific level exists for this (status, office) pair → must match that office
                        (db.CusDecStatusMappings.Any(om =>
                            om.AsycudaStatus == x.Status &&
                            om.OfficeCode != null && om.OfficeCode != "" &&
                            om.OfficeCode == x.OfficeCode)
                         && m.OfficeCode != null && m.OfficeCode != "" && m.OfficeCode == x.OfficeCode)
                        ||
                        // no office-specific level → use default (null or empty office)
                        (!db.CusDecStatusMappings.Any(om =>
                            om.AsycudaStatus == x.Status &&
                            om.OfficeCode != null && om.OfficeCode != "" &&
                            om.OfficeCode == x.OfficeCode)
                         && (m.OfficeCode == null || m.OfficeCode == ""))
                    )))
                .Select(x => x.CusDecId))
        .Union(
            // (b) mapped 'Cancelled' via cus_dec_inspect_statuses
            db.CusDecInspectStatuses
                .Where(s => s.CusDecId.HasValue)
                .Join(db.CusDecs, s => s.CusDecId!.Value, c => c.CusDecId,
                    (s, c) => new { CusDecId = s.CusDecId!.Value, s.Status, c.OfficeCode })
                .Where(x => db.CusDecStatusMappings.Any(m =>
                    m.AsycudaStatus == x.Status &&
                    m.CdnsStatus != null &&
                    m.CdnsStatus.ToLower() == MappedCancelledLower &&
                    (
                        (db.CusDecStatusMappings.Any(om =>
                            om.AsycudaStatus == x.Status &&
                            om.OfficeCode != null && om.OfficeCode != "" &&
                            om.OfficeCode == x.OfficeCode)
                         && m.OfficeCode != null && m.OfficeCode != "" && m.OfficeCode == x.OfficeCode)
                        ||
                        (!db.CusDecStatusMappings.Any(om =>
                            om.AsycudaStatus == x.Status &&
                            om.OfficeCode != null && om.OfficeCode != "" &&
                            om.OfficeCode == x.OfficeCode)
                         && (m.OfficeCode == null || m.OfficeCode == ""))
                    )))
                .Select(x => x.CusDecId));
}
