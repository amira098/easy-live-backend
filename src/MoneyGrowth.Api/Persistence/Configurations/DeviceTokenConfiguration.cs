using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class DeviceTokenConfiguration : BaseEntityConfiguration<DeviceToken>
{
    protected override void ConfigureEntity(EntityTypeBuilder<DeviceToken> builder)
    {
        builder.ToTable("DeviceTokens");
        builder.Property(device => device.Token).IsRequired().HasMaxLength(2048);
        builder.Property(device => device.TokenHash).IsRequired().HasMaxLength(64);
        builder.Property(device => device.Platform)
            .IsRequired()
            .HasConversion(new EnumToStringConverter<DevicePlatform>())
            .HasMaxLength(20);
        builder.Property(device => device.LastSeenAt).IsRequired();
        builder.Property(device => device.IsActive).IsRequired();
        builder.HasIndex(device => device.TokenHash).IsUnique();
        builder.HasIndex(device => new { device.UserId, device.IsActive });
        builder.HasOne(device => device.User)
            .WithMany()
            .HasForeignKey(device => device.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
