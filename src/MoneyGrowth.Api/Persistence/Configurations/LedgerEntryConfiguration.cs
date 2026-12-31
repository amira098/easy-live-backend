using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> builder)
    {
        builder.ToTable("LedgerEntries");
        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.Id).ValueGeneratedNever();
        builder.Property(entry => entry.Type)
            .IsRequired()
            .HasConversion(new EnumToStringConverter<LedgerEntryType>())
            .HasMaxLength(20);
        builder.Property(entry => entry.Amount).HasPrecision(18, 2);
        builder.Property(entry => entry.BalanceAfter).HasPrecision(18, 2);
        builder.Property(entry => entry.ReferenceType).IsRequired().HasMaxLength(100);
        builder.Property(entry => entry.IdempotencyKey).HasMaxLength(200);
        builder.Property(entry => entry.Note).HasMaxLength(2000);
        builder.Property(entry => entry.CreatedAt).IsRequired();
        builder.HasIndex(entry => new { entry.UserCardBalanceId, entry.CreatedAt });
        builder.HasIndex(entry => entry.ReferenceType);
        builder.HasIndex(entry => entry.ReferenceId);
        builder.HasIndex(entry => entry.CreatedAt);
        builder.HasIndex(entry => entry.IdempotencyKey)
            .IsUnique()
            .HasFilter("[IdempotencyKey] IS NOT NULL");
        builder.HasOne(entry => entry.UserCardBalance)
            .WithMany(balance => balance.LedgerEntries)
            .HasForeignKey(entry => entry.UserCardBalanceId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
