namespace Cdns.Application.DTOs.Sync;

public class CusDecContainerSyncRow
{
    public long CusDecExternalSystemNumber { get; set; }
    public string Source { get; set; } = null!;
    public int ContainerKey { get; set; }
    public string? Container { get; set; }
    public string? Location { get; set; }
    public string? CurrentStatus { get; set; }
    public string? Type { get; set; }
    public string? Vessel { get; set; }
    public DateTime? ArrivalDate { get; set; }
    public int ContainerPassNumber { get; set; }
    public Guid GlobalIdentity { get; set; }

    // Intentionally no Size or Voyage — legacy never populates either from Oracle,
    // and we deliberately don't touch those columns at all in the sync (see
    // sync_cus_dec_container.sql), so there's nothing for this DTO to carry.
}