using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class CardPlanEntitlementConfiguration : BaseEntityConfiguration<CardPlanEntitlement>
{
    protected override void ConfigureEntity(EntityTypeBuilder<CardPlanEntitlement> builder)
    {
        builder.ToTable("CardPlanEntitlements");
        builder.Property(entitlement => entitlement.Kind)
            .IsRequired()
            .HasConversion(new EnumToStringConverter<CardPlanEntitlementKind>())
            .HasMaxLength(30);
        builder.Property(entitlement => entitlement.Amount).HasPrecision(18, 2);
        builder.Property(entitlement => entitlement.ServiceCode).HasMaxLength(50);
        builder.HasIndex(entitlement => entitlement.CardPlanId);
        builder.HasIndex(entitlement => entitlement.CategoryId);
        builder.HasIndex(entitlement => entitlement.ServiceCode);
        builder.HasOne(entitlement => entitlement.CardPlan)
            .WithMany(plan => plan.Entitlements)
            .HasForeignKey(entitlement => entitlement.CardPlanId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(entitlement => entitlement.Category)
            .WithMany()
            .HasForeignKey(entitlement => entitlement.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
