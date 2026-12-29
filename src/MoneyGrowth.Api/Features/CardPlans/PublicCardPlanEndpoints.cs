using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.CardPlans;

public sealed class PublicCardPlanEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder groups = app.MapGroup("/api/card-plan-groups")
            .WithTags("Card Plans");

        groups.MapGet("/", async (
            Guid? categoryId,
            CardPlanGroupType? type,
            AppDbContext db,
            CancellationToken ct) =>
        {
            IQueryable<CardPlanGroup> query = db.CardPlanGroups
                .AsNoTracking()
                .Where(group => group.IsActive);

            if (categoryId is { } id)
            {
                query = query.Where(group =>
                    (group.Type == CardPlanGroupType.Category && group.CategoryId == id) ||
                    group.Type == CardPlanGroupType.Group);
            }

            if (type is { } groupType)
            {
                query = query.Where(group => group.Type == groupType);
            }

            List<CardPlanGroupResponse> result = await query
                .OrderBy(group => group.SortOrder)
                .ThenBy(group => group.Name)
                .Select(group => ToGroup(group))
                .ToListAsync(ct);

            return Results.Ok(result);
        })
            .WithName("GetActiveCardPlanGroups")
            .WithSummary("List active card-plan groups")
            .WithDescription("Filters active groups by category and group type.")
            .Produces<IReadOnlyList<CardPlanGroupResponse>>();

        groups.MapGet("/{id:guid}/plans", async (
            Guid id,
            AppDbContext db,
            CancellationToken ct) =>
        {
            CardPlanGroup? group = await db.CardPlanGroups.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == id && item.IsActive, ct);
            if (group is null)
            {
                return Results.NotFound();
            }

            List<CardPlan> plans = await db.CardPlans
                .AsNoTracking()
                .Include(plan => plan.Entitlements)
                .Where(plan => plan.CardPlanGroupId == id && plan.IsActive)
                .OrderBy(plan => plan.SortOrder)
                .ThenBy(plan => plan.Name)
                .ToListAsync(ct);

            var response = plans.Select(ToPlan).ToList();
            return Results.Ok(response);
        })
            .WithName("GetActiveCardPlans")
            .WithSummary("List active plans for a card-plan group")
            .WithDescription("Returns active plans and their entitlements for an active group.")
            .Produces<IReadOnlyList<CardPlanResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static CardPlanGroupResponse ToGroup(CardPlanGroup group)
        => new(group.Id, group.Type, group.CategoryId, group.Name, group.NameAr,
            group.Description, group.ImageUrl, group.IsActive, group.SortOrder,
            group.CreatedAt, group.UpdatedAt);

    private static CardPlanResponse ToPlan(CardPlan plan)
        => new(plan.Id, plan.CardPlanGroupId, plan.Name, plan.Price,
            plan.ValidityDays, plan.IsActive, plan.SortOrder,
            plan.CreatedAt, plan.UpdatedAt,
            plan.Entitlements.Select(ToEntitlement).ToList());

    private static CardPlanEntitlementResponse ToEntitlement(CardPlanEntitlement entitlement)
        => new(entitlement.Id, entitlement.Kind, entitlement.Amount,
            entitlement.CategoryId, entitlement.ServiceCode,
            entitlement.CreatedAt, entitlement.UpdatedAt);
}
