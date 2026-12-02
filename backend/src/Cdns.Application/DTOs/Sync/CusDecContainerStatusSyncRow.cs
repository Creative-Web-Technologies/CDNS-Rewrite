namespace Cdns.Application.DTOs.Sync;

public class CusDecContainerStatusSyncRow
{
    public long CusDecExternalSystemNumber { get; set; }
    public string? ContainerNumber { get; set; }
    public string? Status { get; set; }
    public string? Description { get; set; }
    public DateTime? StatusDateTime { get; set; }
    public long ExternalSystemNumber { get; set; }
    public int ContainerStatusNumber { get; set; }

    // KNOWN LIMITATION (carried over from legacy, not newly introduced here):
    // ExternalSystemNumber/ContainerStatusNumber come from two different Oracle
    // sources depending on which flow produced this row (container-pass flow's
    // IED_ID/DOC_VER vs dispatch flow's IED_ID/DOC_VER, from different track
    // tables). If their numeric ranges ever overlap, a row from one flow could
    // collide with an unrelated row from the other. No discriminator column
    // exists to prevent this, same as legacy. Revisit if ever actually observed.
}