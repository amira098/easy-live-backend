namespace MoneyGrowth.Api.Domain;

public sealed class Provider : BaseEntity
{
    public Guid CategoryId { get; set; }
    public Category Category { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public string? LogoUrl { get; set; }
    public Guid OwnerUserId { get; set; }
    public decimal CommissionPercent { get; set; }
    public bool IsActive { get; set; } = true;
    public ICollection<Branch> Branches { get; set; } = [];
}
