using Cdns.Domain.Entities.CusdecTables;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cdns.Infrastructure.Persistence.Configurations.Cusdec;

public class CusDecContainerStatusConfiguration : IEntityTypeConfiguration<CusDecContainerStatus>
{
    public void Configure(EntityTypeBuilder<CusDecContainerStatus> builder)
    {

        builder.HasKey(x => x.CusDecContainerStatusId);
        builder.Property(x => x.CusDecContainerStatusId).ValueGeneratedOnAdd();

        builder.Property(x => x.Status).HasMaxLength(200);
        builder.Property(x => x.Description); // NVARCHAR(MAX) -> text in Postgres
        builder.Property(x => x.ContainerNumber).HasMaxLength(100);

        builder.Property(x => x.LastSyncDate)
            .IsRequired()
            .HasDefaultValueSql("CURRENT_TIMESTAMP");

        builder.HasOne(x => x.CusDecContainer)
            .WithMany()
            .HasForeignKey(x => x.CusDecContainerId)
            .OnDelete(DeleteBehavior.Restrict);

        // One status row per (event, container): one ASYCUDA status event can cover several
        // containers. Must match ON CONFLICT in sync_cus_dec_container_status.
        builder.HasIndex(x => new { x.ExternalSystemNumber, x.ContainerStatusNumber, x.ContainerNumber }).IsUnique();

        // Container status timeline (replaces the automatic FK index on CusDecContainerId).
        builder.HasIndex(x => new { x.CusDecContainerId, x.StatusDateTime });

        builder.Property(x => x.ExternalSystemNumber).IsRequired();
        builder.Property(x => x.ContainerStatusNumber).IsRequired();
        
    }
}