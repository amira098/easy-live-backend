using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.Catalog;

/// <summary>Defines the supported bulk-price operation modes.</summary>
public enum BulkPriceMode
{
    FixedList
}

/// <summary>Creates or updates a catalog item.</summary>
public sealed record CatalogItemUpsertRequest(
    CatalogItemType Type,
    string Name,
    string? Description,
    string? ImageUrl,
    decimal Price,
    string? Unit,
    string? ServiceCode,
    bool IsActive);

/// <summary>Represents a catalog item returned by the API.</summary>
public sealed record CatalogItemResponse(
    Guid Id,
    Guid ProviderId,
    CatalogItemType Type,
    string Name,
    string? Description,
    string? ImageUrl,
    decimal Price,
    string? Unit,
    string? ServiceCode,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);

/// <summary>Changes one catalog item's price in a bulk fixed-list request.</summary>
public sealed record CatalogItemPriceUpdate(Guid ItemId, decimal Price);

/// <summary>Bulk price update request. Only FixedList is implemented in this phase.</summary>
public sealed record BulkCatalogPriceUpdateRequest(
    BulkPriceMode Mode,
    IReadOnlyList<CatalogItemPriceUpdate> Items);
