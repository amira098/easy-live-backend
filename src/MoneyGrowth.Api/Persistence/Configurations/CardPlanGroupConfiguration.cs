using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class CardPlanGroupConfiguration : BaseEntityConfiguration<CardPlanGroup>
{
    protected override void ConfigureEntity(EntityTypeBuilder<CardPlanGroup> builder)
    {
        builder.ToTable("CardPlanGroups");
        builder.Property(group => group.Type)
            .IsRequired()
            .HasConversion(new EnumToStringConverter<CardPlanGroupType>())
            .HasMaxLength(20);
        builder.Property(group => group.Name).IsRequired().HasMaxLength(150);
        builder.Property(group => group.NameAr).IsRequired().HasMaxLength(150);
        builder.Property(group => group.Description).HasMaxLength(2000);
        builder.Property(group => group.ImageUrl).HasMaxLength(2048);
        builder.Property(group => group.IsActive).IsRequired();
        builder.Property(group => group.SortOrder).IsRequired();
        builder.HasIndex(group => new { group.Type, group.CategoryId });
        builder.HasIndex(group => group.SortOrder);
        builder.HasOne(group => group.Category)
            .WithMany()
            .HasForeignKey(group => group.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
