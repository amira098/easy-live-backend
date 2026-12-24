namespace MoneyGrowth.Api.Domain;

public sealed class CardPlan : BaseEntity
{
    public Guid CardPlanGroupId { get; set; }
    public CardPlanGroup CardPlanGroup { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public int? ValidityDays { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
    public ICollection<CardPlanEntitlement> Entitlements { get; set; } = [];
}
