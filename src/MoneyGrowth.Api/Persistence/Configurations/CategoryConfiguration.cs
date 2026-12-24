using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class CategoryConfiguration : BaseEntityConfiguration<Category>
{
    protected override void ConfigureEntity(EntityTypeBuilder<Category> builder)
    {
        builder.ToTable("Categories");
        builder.Property(category => category.Name).IsRequired().HasMaxLength(100);
        builder.Property(category => category.NameAr).IsRequired().HasMaxLength(100);
        builder.Property(category => category.IconUrl).HasMaxLength(2048);
        builder.Property(category => category.SortOrder).IsRequired();
        builder.Property(category => category.IsActive).IsRequired();
        builder.HasIndex(category => category.Name).IsUnique();
        builder.HasIndex(category => category.SortOrder);
    }
}
