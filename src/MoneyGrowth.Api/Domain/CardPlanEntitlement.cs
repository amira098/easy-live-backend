namespace MoneyGrowth.Api.Domain;

public enum CardPlanEntitlementKind
{
    GoodsCredit,
    ServiceCredit,
    ServiceUnits
}

public sealed class CardPlanEntitlement : BaseEntity
{
    public Guid CardPlanId { get; set; }
    public CardPlan CardPlan { get; set; } = null!;
    public CardPlanEntitlementKind Kind { get; set; }
    public decimal Amount { get; set; }
    public Guid? CategoryId { get; set; }
    public Category? Category { get; set; }
    public string? ServiceCode { get; set; }
}
