using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class BranchConfiguration : BaseEntityConfiguration<Branch>
{
    protected override void ConfigureEntity(EntityTypeBuilder<Branch> builder)
    {
        builder.ToTable("Branches");
        builder.Property(branch => branch.Name).IsRequired().HasMaxLength(150);
        builder.Property(branch => branch.Address).IsRequired().HasMaxLength(500);
        builder.Property(branch => branch.Latitude).HasPrecision(9, 6);
        builder.Property(branch => branch.Longitude).HasPrecision(9, 6);
        builder.Property(branch => branch.IsActive).IsRequired();
        builder.HasIndex(branch => branch.ProviderId);
        builder.HasOne(branch => branch.Provider)
            .WithMany(provider => provider.Branches)
            .HasForeignKey(branch => branch.ProviderId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
