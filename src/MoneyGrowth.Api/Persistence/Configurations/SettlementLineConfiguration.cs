using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class SettlementLineConfiguration : BaseEntityConfiguration<SettlementLine>
{
    protected override void ConfigureEntity(EntityTypeBuilder<SettlementLine> builder)
    {
        builder.ToTable("SettlementLines");
        builder.Property(line => line.Kind)
            .IsRequired()
            .HasConversion(new EnumToStringConverter<SettlementLineKind>())
            .HasMaxLength(30);
        builder.Property(line => line.Amount).HasPrecision(18, 2);
        builder.Property(line => line.CommissionPercentSnapshot).HasPrecision(5, 2);
        builder.Property(line => line.CommissionAmount).HasPrecision(18, 2);
        builder.Property(line => line.NetAmount).HasPrecision(18, 2);
        builder.Property(line => line.ReversalReason).HasMaxLength(2000);
        builder.HasIndex(line => line.SettlementId);
        builder.HasIndex(line => line.RedemptionId, "UX_SettlementLines_Redemption")
            .IsUnique()
            .HasFilter("[Kind] = 'Redemption'");
        builder.HasIndex(line => line.RedemptionId, "UX_SettlementLines_ReversalAdjustment")
            .IsUnique()
            .HasFilter("[Kind] = 'ReversalAdjustment'");
        builder.HasOne(line => line.Settlement)
            .WithMany(settlement => settlement.Lines)
            .HasForeignKey(line => line.SettlementId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(line => line.Redemption)
            .WithMany(redemption => redemption.SettlementLines)
            .HasForeignKey(line => line.RedemptionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
