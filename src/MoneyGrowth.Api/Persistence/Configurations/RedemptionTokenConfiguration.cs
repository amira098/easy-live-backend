using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class RedemptionTokenConfiguration : BaseEntityConfiguration<RedemptionToken>
{
    protected override void ConfigureEntity(EntityTypeBuilder<RedemptionToken> builder)
    {
        builder.ToTable("RedemptionTokens");
        builder.Property(token => token.TokenHash).IsRequired().HasMaxLength(64);
        builder.Property(token => token.Status)
            .IsRequired()
            .HasConversion(new EnumToStringConverter<RedemptionTokenStatus>())
            .HasMaxLength(20);
        builder.Property(token => token.ExpiresAt).IsRequired();
        builder.Property(token => token.FailedAttempts).IsRequired();
        builder.Property(token => token.RowVersion).IsConcurrencyToken();
        builder.HasIndex(token => token.TokenHash).IsUnique();
        builder.HasIndex(token => token.UserId)
            .IsUnique()
            .HasFilter("[Status] = 'Active'");
        builder.HasOne(token => token.User)
            .WithMany()
            .HasForeignKey(token => token.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
