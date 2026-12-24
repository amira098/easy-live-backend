namespace MoneyGrowth.Api.Domain;

public enum StaffRole
{
    Cashier,
    Manager
}

public sealed class StaffMember : BaseEntity
{
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public Guid BranchId { get; set; }
    public Branch Branch { get; set; } = null!;
    public StaffRole Role { get; set; }
    public bool IsActive { get; set; } = true;
}
