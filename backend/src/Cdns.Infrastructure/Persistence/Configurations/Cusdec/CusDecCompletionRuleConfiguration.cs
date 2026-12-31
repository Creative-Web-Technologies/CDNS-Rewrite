using Cdns.Domain.Entities.CusdecTables;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cdns.Infrastructure.Persistence.Configurations.Cusdec;

public class CusDecCompletionRuleConfiguration : IEntityTypeConfiguration<CusDecCompletionRule>
{
    public void Configure(EntityTypeBuilder<CusDecCompletionRule> builder)
    {
        builder.ToTable("cus_dec_completion_rules");

        builder.HasKey(x => x.CompletionRuleId);
        builder.Property(x => x.CompletionRuleId).ValueGeneratedOnAdd();

        builder.Property(x => x.StatusValue).HasMaxLength(100).IsRequired();
        builder.Property(x => x.OfficeCode).HasMaxLength(20).IsRequired().HasDefaultValue(string.Empty);
        builder.Property(x => x.CountsAsExit).IsRequired();

        builder.HasIndex(x => new { x.StatusValue, x.OfficeCode })
            .IsUnique()
            .HasDatabaseName("ix_cus_dec_completion_rules_status_value_office_code");

        // Initial rules. Negative ids keep them clear of identity-generated rows.
        builder.HasData(
            new CusDecCompletionRule { CompletionRuleId = -1, StatusValue = "700", OfficeCode = string.Empty, CountsAsExit = true },
            new CusDecCompletionRule { CompletionRuleId = -2, StatusValue = "Totally exited", OfficeCode = string.Empty, CountsAsExit = true },
            new CusDecCompletionRule { CompletionRuleId = -3, StatusValue = "900", OfficeCode = string.Empty, CountsAsExit = false },
            new CusDecCompletionRule { CompletionRuleId = -4, StatusValue = "Cancelled", OfficeCode = string.Empty, CountsAsExit = false });
    }
}
