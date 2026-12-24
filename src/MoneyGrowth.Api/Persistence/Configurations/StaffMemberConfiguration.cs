using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence.Configurations;

public sealed class StaffMemberConfiguration : BaseEntityConfiguration<StaffMember>
{
    protected override void ConfigureEntity(EntityTypeBuilder<StaffMember> builder)
    {
        builder.ToTable("StaffMembers");
        builder.Property(member => member.Role)
            .IsRequired()
            .HasConversion(new EnumToStringConverter<StaffRole>())
            .HasMaxLength(20);
        builder.Property(member => member.IsActive).IsRequired();
        builder.HasIndex(member => new { member.UserId, member.BranchId }).IsUnique();
        builder.HasOne(member => member.User)
            .WithMany()
            .HasForeignKey(member => member.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(member => member.Branch)
            .WithMany(branch => branch.StaffMembers)
            .HasForeignKey(member => member.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
