using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class CatalogItemConfiguration : BaseEntityConfiguration<CatalogItem>
{
    protected override void ConfigureEntity(EntityTypeBuilder<CatalogItem> builder)
    {
        builder.ToTable("CatalogItems");
        builder.Property(item => item.Type)
            .IsRequired()
            .HasConversion(new EnumToStringConverter<CatalogItemType>())
            .HasMaxLength(20);
        builder.Property(item => item.Name).IsRequired().HasMaxLength(150);
        builder.Property(item => item.Description).HasMaxLength(2000);
        builder.Property(item => item.ImageUrl).HasMaxLength(2048);
        builder.Property(item => item.Price).HasPrecision(18, 2);
        builder.Property(item => item.Unit).HasMaxLength(50);
        builder.Property(item => item.ServiceCode).HasMaxLength(50);
        builder.Property(item => item.IsActive).IsRequired();
        builder.HasIndex(item => item.ProviderId);
        builder.HasIndex(item => new { item.ProviderId, item.Type });
        builder.HasIndex(item => item.Name);
        builder.HasIndex(item => item.ServiceCode);
        builder.HasOne(item => item.Provider)
            .WithMany()
            .HasForeignKey(item => item.ProviderId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
