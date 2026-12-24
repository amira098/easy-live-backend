using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class NotificationConfiguration : BaseEntityConfiguration<Notification>
{
    protected override void ConfigureEntity(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("Notifications");
        builder.Property(notification => notification.Type)
            .IsRequired()
            .HasConversion(new EnumToStringConverter<NotificationType>())
            .HasMaxLength(40);
        builder.Property(notification => notification.Title).IsRequired().HasMaxLength(200);
        builder.Property(notification => notification.TitleAr).IsRequired().HasMaxLength(200);
        builder.Property(notification => notification.Body).IsRequired().HasMaxLength(1000);
        builder.Property(notification => notification.BodyAr).IsRequired().HasMaxLength(1000);
        builder.Property(notification => notification.DataJson).IsRequired();
        builder.Property(notification => notification.IsRead).IsRequired();
        builder.HasIndex(notification => new { notification.UserId, notification.IsRead, notification.CreatedAt });
        builder.HasOne(notification => notification.User)
            .WithMany()
            .HasForeignKey(notification => notification.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
