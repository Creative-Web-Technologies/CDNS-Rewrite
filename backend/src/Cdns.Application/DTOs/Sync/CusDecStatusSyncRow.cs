namespace Cdns.Application.DTOs.Sync;

public class CusDecStatusSyncRow
{
    public long ExternalSystemNumber { get; set; }
    public int CusDecStatusNumber { get; set; }
    public long CusDecExternalSystemNumber { get; set; }
    public string TableName { get; set; } = null!;
    public string? Status { get; set; }
    public string? Description { get; set; }
    public DateTime? StatusDateTime { get; set; }
}