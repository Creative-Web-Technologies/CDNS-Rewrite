namespace Cdns.Application.DTOs.Sync;

public class CusDecInspectionSyncRow
{
    public long CusDecExternalSystemNumber { get; set; }
    public long InspectionInstanceId { get; set; }
    public int KeyFrdNumber { get; set; }
    public string? IssueCode { get; set; }
    public string? Description { get; set; }
    public decimal? Value { get; set; }
    public string? FrdNfr { get; set; }
    public string? FrdUni { get; set; }
    public string? FrdUbr { get; set; }

    // Value is nullable here even though the entity column is non-nullable —
    // the real NULL->0 coercion belongs at the Oracle extraction step (not yet
    // written), and sync_cus_dec_inspection.sql also COALESCEs defensively.
    // Intentionally no GlobalIdentity — CusDecInspection has no such column,
    // unlike CusDec/CusDecItem/CusDecContainer.
}