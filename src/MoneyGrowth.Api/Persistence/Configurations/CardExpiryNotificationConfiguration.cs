using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class CardExpiryNotificationConfiguration : BaseEntityConfiguration<CardExpiryNotification>
{
    protected override void ConfigureEntity(EntityTypeBuilder<CardExpiryNotification> builder)
    {
        builder.ToTable("CardExpiryNotifications");
        builder.Property(notification => notification.ThresholdDays).IsRequired();
        builder.Property(notification => notification.Status)
            .IsRequired()
            .HasConversion(new EnumToStringConverter<ExpiryNotificationStatus>())
            .HasMaxLength(20);
        builder.HasIndex(notification => new { notification.CardId, notification.ThresholdDays }).IsUnique();
        builder.HasOne(notification => notification.Card)
            .WithMany()
            .HasForeignKey(notification => notification.CardId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
