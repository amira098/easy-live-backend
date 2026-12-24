using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class RedemptionLineAllocationConfiguration : BaseEntityConfiguration<RedemptionLineAllocation>
{
    protected override void ConfigureEntity(EntityTypeBuilder<RedemptionLineAllocation> builder)
    {
        builder.ToTable("RedemptionLineAllocations");
        builder.Property(allocation => allocation.AmountOrUnitsDeducted).HasPrecision(18, 2);
        builder.HasIndex(allocation => allocation.RedemptionLineId);
        builder.HasIndex(allocation => allocation.UserCardBalanceId);
        builder.HasOne(allocation => allocation.RedemptionLine)
            .WithMany(line => line.Allocations)
            .HasForeignKey(allocation => allocation.RedemptionLineId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(allocation => allocation.UserCardBalance)
            .WithMany()
            .HasForeignKey(allocation => allocation.UserCardBalanceId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
