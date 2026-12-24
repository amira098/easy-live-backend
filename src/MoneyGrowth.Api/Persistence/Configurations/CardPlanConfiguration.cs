using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class CardPlanConfiguration : BaseEntityConfiguration<CardPlan>
{
    protected override void ConfigureEntity(EntityTypeBuilder<CardPlan> builder)
    {
        builder.ToTable("CardPlans");
        builder.Property(plan => plan.Name).IsRequired().HasMaxLength(150);
        builder.Property(plan => plan.Price).HasPrecision(18, 2);
        builder.Property(plan => plan.ValidityDays);
        builder.Property(plan => plan.IsActive).IsRequired();
        builder.Property(plan => plan.SortOrder).IsRequired();
        builder.HasIndex(plan => new { plan.CardPlanGroupId, plan.SortOrder });
        builder.HasOne(plan => plan.CardPlanGroup)
            .WithMany(group => group.Plans)
            .HasForeignKey(plan => plan.CardPlanGroupId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
