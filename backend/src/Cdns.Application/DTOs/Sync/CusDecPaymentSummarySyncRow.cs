namespace Cdns.Application.DTOs.Sync;

public class CusDecPaymentSummarySyncRow
{
    public string? DeclarantTinNumber { get; set; }
    public string? ConsigneeTinNumber { get; set; }
    public decimal TotalCif { get; set; }
    public decimal TotalTaxPaid { get; set; }
    public decimal InspectionRecoveries { get; set; }
}