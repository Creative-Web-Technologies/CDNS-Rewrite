namespace Cdns.Application.DTOs.Sync;

public class CusDecTaxSyncRow
{
    public long CusDecExternalSystemNumber { get; set; }
    public int ItemNumber { get; set; }
    public int TaxRank { get; set; }
    public string? TaxCode { get; set; }
    public decimal? TaxAmount { get; set; }

    // TaxAmount is nullable here even though the entity column is non-nullable —
    // the real NULL->0 coercion belongs at the Oracle extraction step (not yet
    // written), and sync_cus_dec_tax.sql also COALESCEs defensively.
}