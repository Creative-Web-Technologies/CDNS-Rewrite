using System.Linq.Expressions;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Infrastructure.Persistence;

namespace Cdns.Infrastructure.Services.Dashboard;

/// <summary>
/// Reusable CusDec query helpers used by the member status card.
/// </summary>
internal static class CusDecSpecifications
{
    private const string MappedCancelledLower = "cancelled";

    /// <summary>
    /// Correlated predicate: true when the CusDec has at least one cancelled status.
    /// Matches (a) a raw status value whose LOWER() equals 'cancelled' in either
    /// cus_dec_statuses or cus_dec_inspect_statuses, or (b) a CDNS-mapped label
    /// of 'Cancelled' (case-insensitive) at the winning mapping level (office-specific
    /// beats default; hidden rows included).
    /// Generates four correlated EXISTS subqueries on cus_dec_id — no ids are
    /// loaded into memory. Use with IQueryable&lt;CusDec&gt;.Where() or .Any().
    /// </summary>
    internal static Expression<Func<CusDec, bool>> HasCancelledStatus(CdnsDbContext db) =>
        c =>
            // (a) raw 'cancelled' (case-insensitive) in cus_dec_statuses
            db.CusDecStatuses.Any(s =>
                s.CusDecId == c.CusDecId && s.Status != null && s.Status.ToLower() == MappedCancelledLower)
            // (a) raw 'cancelled' in cus_dec_inspect_statuses
            || db.CusDecInspectStatuses.Any(s =>
                s.CusDecId == c.CusDecId && s.Status != null && s.Status.ToLower() == MappedCancelledLower)
            // (b) mapped 'Cancelled' via cus_dec_statuses
            || db.CusDecStatuses.Any(s =>
                s.CusDecId == c.CusDecId &&
                db.CusDecStatusMappings.Any(m =>
                    m.AsycudaStatus == s.Status &&
                    m.CdnsStatus != null && m.CdnsStatus.ToLower() == MappedCancelledLower &&
                    (
                        (db.CusDecStatusMappings.Any(om =>
                            om.AsycudaStatus == s.Status &&
                            om.OfficeCode != null && om.OfficeCode != "" &&
                            om.OfficeCode == c.OfficeCode)
                         && m.OfficeCode != null && m.OfficeCode != "" && m.OfficeCode == c.OfficeCode)
                        ||
                        (!db.CusDecStatusMappings.Any(om =>
                            om.AsycudaStatus == s.Status &&
                            om.OfficeCode != null && om.OfficeCode != "" &&
                            om.OfficeCode == c.OfficeCode)
                         && (m.OfficeCode == null || m.OfficeCode == ""))
                    )))
            // (b) mapped 'Cancelled' via cus_dec_inspect_statuses
            || db.CusDecInspectStatuses.Any(s =>
                s.CusDecId == c.CusDecId &&
                db.CusDecStatusMappings.Any(m =>
                    m.AsycudaStatus == s.Status &&
                    m.CdnsStatus != null && m.CdnsStatus.ToLower() == MappedCancelledLower &&
                    (
                        (db.CusDecStatusMappings.Any(om =>
                            om.AsycudaStatus == s.Status &&
                            om.OfficeCode != null && om.OfficeCode != "" &&
                            om.OfficeCode == c.OfficeCode)
                         && m.OfficeCode != null && m.OfficeCode != "" && m.OfficeCode == c.OfficeCode)
                        ||
                        (!db.CusDecStatusMappings.Any(om =>
                            om.AsycudaStatus == s.Status &&
                            om.OfficeCode != null && om.OfficeCode != "" &&
                            om.OfficeCode == c.OfficeCode)
                         && (m.OfficeCode == null || m.OfficeCode == ""))
                    )));
}
