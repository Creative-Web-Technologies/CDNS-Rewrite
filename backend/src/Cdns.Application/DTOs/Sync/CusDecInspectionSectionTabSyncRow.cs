namespace Cdns.Application.DTOs.Sync;

public class CusDecInspectionSectionTabSyncRow
{
    public long CusDecExternalSystemNumber { get; set; }
    public long InsTabExternalSystemNumber { get; set; }
    public int KeySecNumber { get; set; }
    public string? SectionName { get; set; }
    public DateTime? SectionDate { get; set; }
}