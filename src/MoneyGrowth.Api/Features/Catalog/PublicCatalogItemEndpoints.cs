using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Pagination;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.Catalog;

public sealed class PublicCatalogItemEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/providers/{providerId:guid}/items", async (
            Guid providerId,
            CatalogItemType? type,
            string? search,
            int? page,
            int? pageSize,
            AppDbContext db,
            CancellationToken ct) =>
        {
            if (!await db.Providers.AnyAsync(
                provider => provider.Id == providerId && provider.IsActive,
                ct))
            {
                return Results.NotFound();
            }

            IQueryable<CatalogItem> query = db.CatalogItems
                .AsNoTracking()
                .Where(item => item.ProviderId == providerId && item.IsActive);

            if (type is { } catalogItemType)
            {
                query = query.Where(item => item.Type == catalogItemType);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                string term = search.Trim();
                query = query.Where(item =>
                    item.Name.Contains(term) ||
                    (item.Description != null && item.Description.Contains(term)) ||
                    (item.ServiceCode != null && item.ServiceCode.Contains(term)));
            }

            PagedResult<CatalogItem> paged = await query
                .OrderBy(item => item.Name)
                .ThenBy(item => item.Id)
                .ToPagedResultAsync(page, pageSize, ct);

            PagedResult<CatalogItemResponse> response = new(
                paged.Items.Select(ToResponse).ToList(),
                paged.Page,
                paged.PageSize,
                paged.TotalCount);

            return Results.Ok(response);
        })
            .WithTags("Catalog")
            .WithName("GetPublicProviderCatalogItems")
            .WithSummary("List active items for an active provider")
            .WithDescription("Returns a paged catalog and supports item-type and text search filters.")
            .Produces<PagedResult<CatalogItemResponse>>();
    }

    private static CatalogItemResponse ToResponse(CatalogItem item)
        => new(item.Id, item.ProviderId, item.Type, item.Name, item.Description,
            item.ImageUrl, item.Price, item.Unit, item.ServiceCode, item.IsActive,
            item.CreatedAt, item.UpdatedAt);
}
