using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class AdminAuditLogConfiguration : BaseEntityConfiguration<AdminAuditLog>
{
    protected override void ConfigureEntity(EntityTypeBuilder<AdminAuditLog> builder)
    {
        builder.ToTable("AdminAuditLogs");
        builder.Property(log => log.Action).IsRequired().HasMaxLength(100);
        builder.Property(log => log.EntityType).IsRequired().HasMaxLength(100);
        builder.Property(log => log.DetailsJson).IsRequired();
        builder.HasIndex(log => log.CreatedAt)
            .IncludeProperties(log => log.Action);
        builder.HasIndex(log => new { log.EntityType, log.EntityId, log.CreatedAt });
        builder.HasIndex(log => new { log.AdminUserId, log.CreatedAt });
        builder.HasOne(log => log.AdminUser)
            .WithMany()
            .HasForeignKey(log => log.AdminUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
