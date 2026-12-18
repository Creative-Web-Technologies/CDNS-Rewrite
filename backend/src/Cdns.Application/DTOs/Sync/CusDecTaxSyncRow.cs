namespace Cdns.Application.DTOs.Sync;

public class CusDecTaxSyncRow
{
    public long CusDecExternalSystemNumber { get; set; }
    public int ItemNumber { get; set; }
    public int TaxRank { get; set; }
    public string? TaxCode { get; set; }
    public decimal? TaxAmount { get; set; }

    // TaxAmount is nullable here even though the entity column is non-nullable. The
    // Oracle extraction step (AsycudaSyncService.GetChangedCusDecTaxesAsync) already
    // coerces NULL TAX_LIN_AMT to 0, matching legacy, and sync_cus_dec_tax.sql also
    // COALESCEs defensively.
}