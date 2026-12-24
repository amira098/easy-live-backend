using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class SettlementConfiguration : BaseEntityConfiguration<Settlement>
{
    protected override void ConfigureEntity(EntityTypeBuilder<Settlement> builder)
    {
        builder.ToTable("Settlements");
        builder.Property(settlement => settlement.PeriodStart).IsRequired();
        builder.Property(settlement => settlement.PeriodEnd).IsRequired();
        builder.Property(settlement => settlement.PeriodStartUtc).IsRequired();
        builder.Property(settlement => settlement.PeriodEndUtc).IsRequired();
        builder.Property(settlement => settlement.GrossAmount).HasPrecision(18, 2);
        builder.Property(settlement => settlement.CommissionAmount).HasPrecision(18, 2);
        builder.Property(settlement => settlement.NetAmount).HasPrecision(18, 2);
        builder.Property(settlement => settlement.Status)
            .IsRequired()
            .HasConversion(new EnumToStringConverter<SettlementStatus>())
            .HasMaxLength(20);
        builder.Property(settlement => settlement.PaymentReference).HasMaxLength(200);
        builder.Property(settlement => settlement.Notes).HasMaxLength(2000);
        builder.Property(settlement => settlement.IsDeleted).IsRequired();
        builder.Property(settlement => settlement.RowVersion).IsConcurrencyToken();
        builder.HasIndex(settlement => new { settlement.ProviderId, settlement.PeriodStartUtc });
        builder.HasIndex(settlement => new { settlement.ProviderId, settlement.Status, settlement.IsDeleted });
        builder.HasOne(settlement => settlement.Provider)
            .WithMany()
            .HasForeignKey(settlement => settlement.ProviderId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(settlement => settlement.ApprovedBy)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(settlement => settlement.PaidBy)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
