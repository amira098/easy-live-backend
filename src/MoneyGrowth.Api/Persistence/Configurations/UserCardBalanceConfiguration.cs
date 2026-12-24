using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class UserCardBalanceConfiguration : BaseEntityConfiguration<UserCardBalance>
{
    protected override void ConfigureEntity(EntityTypeBuilder<UserCardBalance> builder)
    {
        builder.ToTable("UserCardBalances");
        builder.Property(balance => balance.Kind)
            .IsRequired()
            .HasConversion(new EnumToStringConverter<CardPlanEntitlementKind>())
            .HasMaxLength(30);
        builder.Property(balance => balance.ServiceCode).HasMaxLength(50);
        builder.Property(balance => balance.InitialAmount).HasPrecision(18, 2);
        builder.Property(balance => balance.RemainingAmount).HasPrecision(18, 2);
        builder.Property(balance => balance.RowVersion).IsConcurrencyToken();
        builder.HasIndex(balance => balance.UserCardId);
        builder.HasIndex(balance => new { balance.UserCardId, balance.Kind, balance.CategoryId, balance.ServiceCode });
        builder.HasOne(balance => balance.UserCard)
            .WithMany(card => card.Balances)
            .HasForeignKey(balance => balance.UserCardId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
