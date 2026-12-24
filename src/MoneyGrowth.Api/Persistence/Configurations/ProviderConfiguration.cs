using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class ProviderConfiguration : BaseEntityConfiguration<Provider>
{
    protected override void ConfigureEntity(EntityTypeBuilder<Provider> builder)
    {
        builder.ToTable("Providers");
        builder.Property(provider => provider.Name).IsRequired().HasMaxLength(150);
        builder.Property(provider => provider.LogoUrl).HasMaxLength(2048);
        builder.Property(provider => provider.CommissionPercent).HasPrecision(5, 2);
        builder.Property(provider => provider.OwnerUserId).IsRequired();
        builder.Property(provider => provider.IsActive).IsRequired();
        builder.HasIndex(provider => provider.CategoryId);
        builder.HasIndex(provider => provider.Name).IsUnique();
        builder.HasOne(provider => provider.Category)
            .WithMany()
            .HasForeignKey(provider => provider.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
