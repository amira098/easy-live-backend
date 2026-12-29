using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Validation;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.Catalog;

public sealed class ProviderCatalogItemEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder providerItems = app.MapGroup("/api/provider/items")
            .RequireAuthorization(Policies.ProviderOnly)
            .WithTags("Provider Catalog Items");

        providerItems.MapGet("/", async (
            ICurrentUser currentUser,
            AppDbContext db,
            CancellationToken ct) =>
        {
            Provider? provider = await GetOwnedProviderAsync(currentUser, db, ct);
            if (provider is null)
            {
                return Results.NotFound();
            }

            List<CatalogItemResponse> items = await db.CatalogItems
                .AsNoTracking()
                .Where(item => item.ProviderId == provider.Id)
                .OrderBy(item => item.Name)
                .Select(item => ToResponse(item))
                .ToListAsync(ct);

            return Results.Ok(items);
        })
            .WithName("GetOwnedProviderCatalogItems")
            .WithSummary("List items owned by the authenticated provider")
            .WithDescription("Returns all catalog items belonging to the provider resolved from the authenticated account.")
            .Produces<IReadOnlyList<CatalogItemResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        providerItems.MapPost("/", async (
            CatalogItemUpsertRequest request,
            ICurrentUser currentUser,
            AppDbContext db,
            CancellationToken ct) =>
        {
            Provider? provider = await GetOwnedProviderAsync(currentUser, db, ct);
            if (provider is null)
            {
                return Results.NotFound();
            }

            var item = new CatalogItem
            {
                ProviderId = provider.Id,
                Type = request.Type,
                Name = request.Name,
                Description = request.Description,
                ImageUrl = request.ImageUrl,
                Price = request.Price,
                Unit = request.Unit,
                ServiceCode = request.Type == CatalogItemType.Service ? request.ServiceCode : null,
                IsActive = request.IsActive
            };
            db.CatalogItems.Add(item);
            await db.SaveChangesAsync(ct);

            return Results.Created($"/api/provider/items/{item.Id}", ToResponse(item));
        })
            .WithValidation<CatalogItemUpsertRequest>()
            .WithName("CreateProviderCatalogItem")
            .WithSummary("Create a provider catalog item")
            .WithDescription("Creates an item owned by the authenticated provider.")
            .Produces<CatalogItemResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        providerItems.MapPut("/{id:guid}", async (
            Guid id,
            CatalogItemUpsertRequest request,
            ICurrentUser currentUser,
            AppDbContext db,
            CancellationToken ct) =>
        {
            Provider? provider = await GetOwnedProviderAsync(currentUser, db, ct);
            if (provider is null)
            {
                return Results.NotFound();
            }

            CatalogItem? item = await db.CatalogItems.FirstOrDefaultAsync(
                catalogItem => catalogItem.Id == id,
                ct);
            if (item is null)
            {
                return Results.NotFound();
            }

            if (item.ProviderId != provider.Id)
            {
                return Results.Forbid();
            }

            item.Type = request.Type;
            item.Name = request.Name;
            item.Description = request.Description;
            item.ImageUrl = request.ImageUrl;
            item.Price = request.Price;
            item.Unit = request.Unit;
            item.ServiceCode = request.Type == CatalogItemType.Service ? request.ServiceCode : null;
            item.IsActive = request.IsActive;
            await db.SaveChangesAsync(ct);

            return Results.Ok(ToResponse(item));
        })
            .WithValidation<CatalogItemUpsertRequest>()
            .WithName("UpdateProviderCatalogItem")
            .WithSummary("Update a provider catalog item")
            .WithDescription("Updates an item only when it belongs to the authenticated provider.")
            .Produces<CatalogItemResponse>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        providerItems.MapPatch("/{id:guid}/activate", async (
            Guid id,
            ICurrentUser currentUser,
            AppDbContext db,
            CancellationToken ct) =>
        {
            Provider? provider = await GetOwnedProviderAsync(currentUser, db, ct);
            if (provider is null)
            {
                return Results.NotFound();
            }

            CatalogItem? item = await db.CatalogItems.FirstOrDefaultAsync(
                catalogItem => catalogItem.Id == id,
                ct);
            if (item is null)
            {
                return Results.NotFound();
            }

            if (item.ProviderId != provider.Id)
            {
                return Results.Forbid();
            }

            item.IsActive = true;
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToResponse(item));
        })
            .WithName("ActivateProviderCatalogItem")
            .WithSummary("Activate a provider catalog item")
            .WithDescription("Activates an item only when it belongs to the authenticated provider.")
            .Produces<CatalogItemResponse>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        providerItems.MapPatch("/{id:guid}/deactivate", async (
            Guid id,
            ICurrentUser currentUser,
            AppDbContext db,
            CancellationToken ct) =>
        {
            Provider? provider = await GetOwnedProviderAsync(currentUser, db, ct);
            if (provider is null)
            {
                return Results.NotFound();
            }

            CatalogItem? item = await db.CatalogItems.FirstOrDefaultAsync(
                catalogItem => catalogItem.Id == id,
                ct);
            if (item is null)
            {
                return Results.NotFound();
            }

            if (item.ProviderId != provider.Id)
            {
                return Results.Forbid();
            }

            item.IsActive = false;
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToResponse(item));
        })
            .WithName("DeactivateProviderCatalogItem")
            .WithSummary("Deactivate a provider catalog item")
            .WithDescription("Deactivates an item only when it belongs to the authenticated provider.")
            .Produces<CatalogItemResponse>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        providerItems.MapPost("/bulk-prices", async (
            BulkCatalogPriceUpdateRequest request,
            ICurrentUser currentUser,
            AppDbContext db,
            CancellationToken ct) =>
        {
            return await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
            {
                Provider? provider = await GetOwnedProviderAsync(currentUser, db, ct);
                if (provider is null)
                {
                    return Results.NotFound();
                }

                Guid[] ids = request.Items.Select(update => update.ItemId).Distinct().ToArray();
                Dictionary<Guid, CatalogItem> items = await db.CatalogItems
                    .Where(item => ids.Contains(item.Id))
                    .ToDictionaryAsync(item => item.Id, ct);

                if (items.Count != ids.Length)
                {
                    throw new AppException(
                        StatusCodes.Status400BadRequest,
                        "Invalid catalog items",
                        "One or more catalog items do not exist.");
                }

                CatalogItem[] foreignItems = items.Values
                    .Where(item => item.ProviderId != provider.Id)
                    .ToArray();
                if (foreignItems.Length > 0)
                {
                    throw new AppException(
                        StatusCodes.Status403Forbidden,
                        "Forbidden",
                        "One or more catalog items belong to another provider.");
                }

                foreach (CatalogItemPriceUpdate update in request.Items)
                {
                    items[update.ItemId].Price = update.Price;
                }

                await db.SaveChangesAsync(ct);

                return Results.Ok(request.Items);
            }, ct);
        })
            .WithValidation<BulkCatalogPriceUpdateRequest>()
            .WithName("BulkUpdateProviderCatalogPrices")
            .WithSummary("Update multiple provider catalog prices")
            .WithDescription("Updates prices atomically after validating every item belongs to the authenticated provider.")
            .Produces<IReadOnlyList<CatalogItemPriceUpdate>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        providerItems.MapDelete("/{id:guid}", async (
            Guid id,
            ICurrentUser currentUser,
            AppDbContext db,
            CancellationToken ct) =>
        {
            Provider? provider = await GetOwnedProviderAsync(currentUser, db, ct);
            if (provider is null)
            {
                return Results.NotFound();
            }

            CatalogItem? item = await db.CatalogItems.FirstOrDefaultAsync(
                catalogItem => catalogItem.Id == id,
                ct);
            if (item is null)
            {
                return Results.NotFound();
            }

            if (item.ProviderId != provider.Id)
            {
                return Results.Forbid();
            }

            item.IsActive = false;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        })
            .WithName("DeleteProviderCatalogItem")
            .WithSummary("Soft-delete a provider catalog item")
            .WithDescription("Sets IsActive to false for an item owned by the authenticated provider.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Provider?> GetOwnedProviderAsync(
        ICurrentUser currentUser,
        AppDbContext db,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return null;
        }

        return await db.Providers.FirstOrDefaultAsync(
            provider => provider.OwnerUserId == userId,
            ct);
    }

    private static CatalogItemResponse ToResponse(CatalogItem item)
        => new(item.Id, item.ProviderId, item.Type, item.Name, item.Description,
            item.ImageUrl, item.Price, item.Unit, item.ServiceCode, item.IsActive,
            item.CreatedAt, item.UpdatedAt);
}
