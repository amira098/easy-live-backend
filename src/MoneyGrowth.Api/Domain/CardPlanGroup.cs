namespace MoneyGrowth.Api.Domain;

public enum CardPlanGroupType
{
    Category,
    Group
}

public sealed class CardPlanGroup : BaseEntity
{
    public CardPlanGroupType Type { get; set; }
    public Guid? CategoryId { get; set; }
    public Category? Category { get; set; }
    public string Name { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? ImageUrl { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
    public ICollection<CardPlan> Plans { get; set; } = [];
}
