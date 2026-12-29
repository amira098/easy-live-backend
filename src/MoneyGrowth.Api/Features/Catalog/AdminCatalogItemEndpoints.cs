using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.Catalog;

public sealed class AdminCatalogItemEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder items = app.MapGroup("/api/admin/items")
            .RequireAuthorization(Policies.AdminOnly)
            .WithTags("Admin Catalog Items");

        items.MapGet("/", async (
            Guid? providerId,
            CatalogItemType? type,
            string? search,
            AppDbContext db,
            CancellationToken ct) =>
        {
            IQueryable<CatalogItem> query = db.CatalogItems.AsNoTracking();

            if (providerId is { } id)
            {
                query = query.Where(item => item.ProviderId == id);
            }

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

            List<CatalogItemResponse> result = await query
                .OrderBy(item => item.Name)
                .Select(item => ToResponse(item))
                .ToListAsync(ct);

            return Results.Ok(result);
        })
            .WithName("SearchAdminCatalogItems")
            .WithSummary("Search catalog items")
            .WithDescription("Filters all catalog items by provider, item type, and text search.")
            .Produces<IReadOnlyList<CatalogItemResponse>>();

        items.MapDelete("/{id:guid}", async (
            Guid id,
            AppDbContext db,
            CancellationToken ct) =>
        {
            CatalogItem? item = await db.CatalogItems.FirstOrDefaultAsync(
                catalogItem => catalogItem.Id == id,
                ct);
            if (item is null)
            {
                return Results.NotFound();
            }

            item.IsActive = false;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        })
            .WithName("DeactivateAdminCatalogItem")
            .WithSummary("Deactivate a catalog item")
            .WithDescription("Performs a soft deactivation by setting IsActive to false.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static CatalogItemResponse ToResponse(CatalogItem item)
        => new(item.Id, item.ProviderId, item.Type, item.Name, item.Description,
            item.ImageUrl, item.Price, item.Unit, item.ServiceCode, item.IsActive,
            item.CreatedAt, item.UpdatedAt);
}
