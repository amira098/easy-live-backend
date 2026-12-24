using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class DashboardSectionConfiguration : BaseEntityConfiguration<DashboardSection>
{
    protected override void ConfigureEntity(EntityTypeBuilder<DashboardSection> builder)
    {
        builder.ToTable("DashboardSections");
        builder.Property(section => section.Key).IsRequired().HasMaxLength(100);
        builder.Property(section => section.Title).IsRequired().HasMaxLength(200);
        builder.Property(section => section.TitleAr).IsRequired().HasMaxLength(200);
        builder.Property(section => section.IsEnabled).IsRequired();
        builder.Property(section => section.SortOrder).IsRequired();
        builder.Property(section => section.Kind)
            .IsRequired()
            .HasConversion(new EnumToStringConverter<DashboardSectionKind>())
            .HasMaxLength(20);
        builder.Property(section => section.Target).IsRequired().HasMaxLength(300);
        builder.HasIndex(section => section.Key).IsUnique();
        builder.HasIndex(section => new { section.IsEnabled, section.SortOrder });
    }
}
