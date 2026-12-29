using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Pagination;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.Catalog;

public sealed class CatalogEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder categories = app.MapGroup("/api/categories")
            .WithTags("Catalog");

        categories.MapGet("/", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.Categories
                .Where(category => category.IsActive)
                .OrderBy(category => category.SortOrder)
                .ThenBy(category => category.Name)
                .Select(category => new CategoryResponse(
                    category.Id,
                    category.Name,
                    category.NameAr,
                    category.IconUrl,
                    category.SortOrder,
                    category.IsActive,
                    category.CreatedAt,
                    category.UpdatedAt))
                .ToListAsync(ct)))
            .WithName("GetActiveCategories")
            .WithSummary("List active categories")
            .WithDescription("Returns active categories ordered by sort order and name.")
            .Produces<IReadOnlyList<CategoryResponse>>();

        categories.MapGet("/{id:guid}/providers", async (
            Guid id,
            int? page,
            int? pageSize,
            AppDbContext db,
            CancellationToken ct) =>
        {
            if (!await db.Categories.AnyAsync(
                category => category.Id == id && category.IsActive,
                ct))
            {
                return Results.NotFound();
            }

            IQueryable<Domain.Provider> orderedProviders = db.Providers
                .Include(provider => provider.Branches)
                .Where(provider => provider.CategoryId == id && provider.IsActive)
                .OrderBy(provider => provider.Name);

            PagedResult<Domain.Provider> pageResult =
                await orderedProviders.ToPagedResultAsync(page, pageSize, ct);

            var response = new PagedResult<CatalogProviderResponse>(
                pageResult.Items.Select(provider => new CatalogProviderResponse(
                    provider.Id,
                    provider.Name,
                    provider.LogoUrl,
                    provider.CommissionPercent,
                    provider.Branches
                        .Where(branch => branch.IsActive)
                        .OrderBy(branch => branch.Name)
                        .Select(ToBranch)
                        .ToList())).ToList(),
                pageResult.Page,
                pageResult.PageSize,
                pageResult.TotalCount);

            return Results.Ok(response);
        })
            .WithName("GetCategoryProviders")
            .WithSummary("List active providers for a category")
            .WithDescription("Returns paged active providers and their active branches; category and provider activity are enforced.")
            .Produces<PagedResult<CatalogProviderResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static BranchResponse ToBranch(Domain.Branch branch)
        => new(branch.Id, branch.ProviderId, branch.Name, branch.Address, branch.Latitude,
            branch.Longitude, branch.IsActive, branch.CreatedAt, branch.UpdatedAt);
}
