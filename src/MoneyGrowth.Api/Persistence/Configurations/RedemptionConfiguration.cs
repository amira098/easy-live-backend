using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class RedemptionConfiguration : BaseEntityConfiguration<Redemption>
{
    protected override void ConfigureEntity(EntityTypeBuilder<Redemption> builder)
    {
        builder.ToTable("Redemptions");
        builder.Property(redemption => redemption.TotalAmount).HasPrecision(18, 2);
        builder.Property(redemption => redemption.Status)
            .IsRequired()
            .HasConversion(new EnumToStringConverter<RedemptionStatus>())
            .HasMaxLength(20);
        builder.Property(redemption => redemption.IdempotencyKey).IsRequired().HasMaxLength(200);
        builder.Property(redemption => redemption.ReversalReason).HasMaxLength(2000);
        builder.Property(redemption => redemption.ReversalNotes).HasMaxLength(500);
        builder.Property(redemption => redemption.RowVersion).IsConcurrencyToken();
        builder.Property(redemption => redemption.CreatedAt).IsRequired();
        builder.HasIndex(redemption => new { redemption.BranchId, redemption.IdempotencyKey }).IsUnique();
        builder.HasIndex(redemption => new { redemption.UserId, redemption.CreatedAt });
        builder.HasIndex(redemption => new { redemption.ProviderId, redemption.CreatedAt })
            .IncludeProperties(redemption => new
            {
                redemption.Status,
                redemption.BranchId,
                redemption.CashierUserId,
                redemption.TotalAmount
            });
        builder.HasIndex(redemption => redemption.CreatedAt)
            .IncludeProperties(redemption => new
            {
                redemption.Status,
                redemption.ProviderId,
                redemption.BranchId,
                redemption.CashierUserId,
                redemption.TotalAmount
            });
        builder.HasIndex(redemption => new { redemption.ProviderId, redemption.ReversedAt })
            .HasFilter("[Status] = 'Reversed'");
        builder.HasIndex(redemption => redemption.RedemptionTokenId)
            .IsUnique()
            .HasFilter("[RedemptionTokenId] IS NOT NULL");
        builder.HasOne(redemption => redemption.RedemptionToken)
            .WithMany()
            .HasForeignKey(redemption => redemption.RedemptionTokenId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(redemption => redemption.User)
            .WithMany()
            .HasForeignKey(redemption => redemption.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(redemption => redemption.Branch)
            .WithMany()
            .HasForeignKey(redemption => redemption.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(redemption => redemption.Provider)
            .WithMany()
            .HasForeignKey(redemption => redemption.ProviderId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
