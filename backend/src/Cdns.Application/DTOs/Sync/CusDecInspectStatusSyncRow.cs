namespace Cdns.Application.DTOs.Sync;

public class CusDecInspectStatusSyncRow
{
    public long ExternalSystemNumber { get; set; }
    public long CusDecExternalSystemNumber { get; set; }
    public string TableName { get; set; } = null!;
    public string Status { get; set; } = null!;
    public int? CusDecStatusNumber { get; set; }
    public string? Description { get; set; }
    public DateTime? StatusDateTime { get; set; }
}