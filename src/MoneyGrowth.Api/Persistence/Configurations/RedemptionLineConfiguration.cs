using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class RedemptionLineConfiguration : BaseEntityConfiguration<RedemptionLine>
{
    protected override void ConfigureEntity(EntityTypeBuilder<RedemptionLine> builder)
    {
        builder.ToTable("RedemptionLines");
        builder.Property(line => line.Type)
            .IsRequired()
            .HasConversion(new EnumToStringConverter<CatalogItemType>())
            .HasMaxLength(20);
        builder.Property(line => line.ItemNameSnapshot).IsRequired().HasMaxLength(200);
        builder.Property(line => line.Quantity).IsRequired();
        builder.Property(line => line.UnitPriceSnapshot).HasPrecision(18, 2);
        builder.Property(line => line.LineTotal).HasPrecision(18, 2);
        builder.HasIndex(line => line.RedemptionId)
            .IncludeProperties(line => new
            {
                line.CatalogItemId,
                line.Quantity,
                line.UnitPriceSnapshot,
                line.LineTotal
            });
        builder.HasIndex(line => line.CatalogItemId);
        builder.HasOne(line => line.Redemption)
            .WithMany(redemption => redemption.Lines)
            .HasForeignKey(line => line.RedemptionId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<CatalogItem>()
            .WithMany()
            .HasForeignKey(line => line.CatalogItemId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
