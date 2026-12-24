namespace MoneyGrowth.Api.Domain;

public enum CatalogItemType
{
    Goods,
    Service
}

public sealed class CatalogItem : BaseEntity
{
    public Guid ProviderId { get; set; }
    public Provider Provider { get; set; } = null!;
    public CatalogItemType Type { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? ImageUrl { get; set; }
    public decimal Price { get; set; }
    public string? Unit { get; set; }
    public string? ServiceCode { get; set; }
    public bool IsActive { get; set; } = true;
}
