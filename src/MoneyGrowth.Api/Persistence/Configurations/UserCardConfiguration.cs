using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class UserCardConfiguration : BaseEntityConfiguration<UserCard>
{
    protected override void ConfigureEntity(EntityTypeBuilder<UserCard> builder)
    {
        builder.ToTable("UserCards");
        builder.Property(card => card.Status)
            .IsRequired()
            .HasConversion(new EnumToStringConverter<UserCardStatus>())
            .HasMaxLength(20);
        builder.Property(card => card.GroupType)
            .IsRequired()
            .HasConversion(new EnumToStringConverter<CardPlanGroupType>())
            .HasMaxLength(20);
        builder.Property(card => card.PricePaid).HasPrecision(18, 2);
        builder.Property(card => card.PlanName).IsRequired().HasMaxLength(150);
        builder.Property(card => card.GroupName).IsRequired().HasMaxLength(150);
        builder.Property(card => card.ValidityDaysSnapshot);
        builder.Property(card => card.EntitlementsSnapshot).IsRequired();
        builder.HasIndex(card => card.UserId);
        builder.HasIndex(card => card.CardPlanId);
        builder.HasIndex(card => card.Status);
        builder.HasIndex(card => new { card.UserId, card.Status });
        builder.HasOne(card => card.User)
            .WithMany()
            .HasForeignKey(card => card.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
