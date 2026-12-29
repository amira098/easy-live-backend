using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Validation;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.AdminDashboard;
using MoneyGrowth.Api.Features.Settlements;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.CardPlans;

public sealed class AdminCardPlanEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder admin = app.MapGroup("/api/admin")
            .RequireAuthorization(Policies.AdminOnly)
            .WithTags("Card Plans");

        RouteGroupBuilder groups = admin.MapGroup("/card-plan-groups");

        groups.MapGet("/", async (CardPlanGroupType? type, Guid? categoryId,
            AppDbContext db, CancellationToken ct) =>
        {
            IQueryable<CardPlanGroup> query = db.CardPlanGroups.AsNoTracking();
            if (type is { } groupType)
            {
                query = query.Where(group => group.Type == groupType);
            }
            if (categoryId is { } id)
            {
                query = query.Where(group => group.CategoryId == id);
            }

            List<CardPlanGroupResponse> result = await query
                .OrderBy(group => group.SortOrder)
                .ThenBy(group => group.Name)
                .Select(group => ToGroup(group))
                .ToListAsync(ct);
            return Results.Ok(result);
        })
            .WithName("GetAdminCardPlanGroups")
            .WithSummary("List card-plan groups")
            .WithDescription("Lists groups with optional type and category filters.")
            .Produces<IReadOnlyList<CardPlanGroupResponse>>();

        groups.MapGet("/{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) =>
        {
            CardPlanGroup? group = await db.CardPlanGroups.FirstOrDefaultAsync(
                item => item.Id == id, ct);
            return group is null ? Results.NotFound() : Results.Ok(ToGroup(group));
        })
            .WithName("GetAdminCardPlanGroup")
            .WithSummary("Get a card-plan group")
            .WithDescription("Returns a card-plan group by ID.")
            .Produces<CardPlanGroupResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        groups.MapPost("/", async (CardPlanGroupUpsertRequest request,
            AppDbContext db, CancellationToken ct) =>
        {
            await ValidateGroupRequestAsync(request, db, ct);
            var group = new CardPlanGroup
            {
                Type = request.Type,
                CategoryId = request.Type == CardPlanGroupType.Category ? request.CategoryId : null,
                Name = request.Name,
                NameAr = request.NameAr,
                Description = request.Description,
                ImageUrl = request.ImageUrl,
                IsActive = request.IsActive,
                SortOrder = request.SortOrder
            };
            db.CardPlanGroups.Add(group);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/admin/card-plan-groups/{group.Id}", ToGroup(group));
        })
            .WithValidation<CardPlanGroupUpsertRequest>()
            .WithName("CreateAdminCardPlanGroup")
            .WithSummary("Create a card-plan group")
            .WithDescription("Creates a category-specific or general card-plan group.")
            .Produces<CardPlanGroupResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        groups.MapPut("/{id:guid}", async (Guid id, CardPlanGroupUpsertRequest request,
            AppDbContext db, CancellationToken ct) =>
        {
            CardPlanGroup? group = await db.CardPlanGroups.FirstOrDefaultAsync(
                item => item.Id == id, ct);
            if (group is null)
            {
                return Results.NotFound();
            }

            await ValidateGroupRequestAsync(request, db, ct);
            group.Type = request.Type;
            group.CategoryId = request.Type == CardPlanGroupType.Category ? request.CategoryId : null;
            group.Name = request.Name;
            group.NameAr = request.NameAr;
            group.Description = request.Description;
            group.ImageUrl = request.ImageUrl;
            group.IsActive = request.IsActive;
            group.SortOrder = request.SortOrder;
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToGroup(group));
        })
            .WithValidation<CardPlanGroupUpsertRequest>()
            .WithName("UpdateAdminCardPlanGroup")
            .WithSummary("Update a card-plan group")
            .WithDescription("Updates group fields and category applicability.")
            .Produces<CardPlanGroupResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        groups.MapDelete("/{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) =>
        {
            CardPlanGroup? group = await db.CardPlanGroups.FirstOrDefaultAsync(
                item => item.Id == id, ct);
            if (group is null)
            {
                return Results.NotFound();
            }

            group.IsActive = false;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        })
            .WithName("DeactivateAdminCardPlanGroup")
            .WithSummary("Deactivate a card-plan group")
            .WithDescription("Soft-deactivates a card-plan group.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        RouteGroupBuilder plans = admin.MapGroup("/card-plans");

        plans.MapGet("/", async (Guid? groupId, AppDbContext db, CancellationToken ct) =>
        {
            IQueryable<CardPlan> query = db.CardPlans
                .AsNoTracking()
                .Include(plan => plan.Entitlements);
            if (groupId is { } id)
            {
                query = query.Where(plan => plan.CardPlanGroupId == id);
            }

            List<CardPlanResponse> result = await query
                .OrderBy(plan => plan.SortOrder)
                .ThenBy(plan => plan.Name)
                .Select(plan => ToPlan(plan))
                .ToListAsync(ct);
            return Results.Ok(result);
        })
            .WithName("GetAdminCardPlans")
            .WithSummary("List card plans")
            .WithDescription("Lists plans and entitlements, optionally filtered by group.")
            .Produces<IReadOnlyList<CardPlanResponse>>();

        plans.MapGet("/{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) =>
        {
            CardPlan? plan = await db.CardPlans
                .Include(item => item.Entitlements)
                .FirstOrDefaultAsync(item => item.Id == id, ct);
            return plan is null ? Results.NotFound() : Results.Ok(ToPlan(plan));
        })
            .WithName("GetAdminCardPlan")
            .WithSummary("Get a card plan")
            .WithDescription("Returns a card plan and all of its entitlements.")
            .Produces<CardPlanResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        plans.MapPost("/", async (CreateCardPlanRequest request,
            AppDbContext db, CancellationToken ct) =>
        {
            return await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
            {
                if (!await db.CardPlanGroups.AnyAsync(
                    group => group.Id == request.CardPlanGroupId, ct))
                {
                    throw new AppException(
                        StatusCodes.Status400BadRequest,
                        "Invalid plan group",
                        "The card-plan group does not exist.");
                }

                await ValidateEntitlementsAsync(request.Entitlements, db, ct);

                var plan = new CardPlan
                {
                    CardPlanGroupId = request.CardPlanGroupId,
                    Name = request.Name,
                    Price = request.Price,
                    ValidityDays = request.ValidityDays,
                    IsActive = request.IsActive,
                    SortOrder = request.SortOrder
                };
                db.CardPlans.Add(plan);
                await db.SaveChangesAsync(ct);

                foreach (CardPlanEntitlementRequest entitlementRequest in request.Entitlements)
                {
                    db.CardPlanEntitlements.Add(new CardPlanEntitlement
                    {
                        CardPlanId = plan.Id,
                        Kind = entitlementRequest.Kind,
                        Amount = entitlementRequest.Amount,
                        CategoryId = entitlementRequest.CategoryId,
                        ServiceCode = entitlementRequest.ServiceCode
                    });
                }

                await db.SaveChangesAsync(ct);
                await db.Entry(plan).Collection(item => item.Entitlements).LoadAsync(ct);

                return Results.Created($"/api/admin/card-plans/{plan.Id}", ToPlan(plan));
            }, ct);
        })
            .WithValidation<CreateCardPlanRequest>()
            .WithName("CreateAdminCardPlan")
            .WithSummary("Create a card plan with entitlements")
            .WithDescription("Creates a plan and its entitlement records in one transaction.")
            .Produces<CardPlanResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        plans.MapPut("/{id:guid}", async (Guid id, UpdateCardPlanRequest request,
            AppDbContext db, CancellationToken ct) =>
        {
            CardPlan? plan = await db.CardPlans
                .Include(item => item.Entitlements)
                .FirstOrDefaultAsync(item => item.Id == id, ct);
            if (plan is null)
            {
                return Results.NotFound();
            }

            plan.Name = request.Name;
            plan.Price = request.Price;
            plan.ValidityDays = request.ValidityDays;
            plan.IsActive = request.IsActive;
            plan.SortOrder = request.SortOrder;
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToPlan(plan));
        })
            .WithValidation<UpdateCardPlanRequest>()
            .WithName("UpdateAdminCardPlan")
            .WithSummary("Update card-plan details")
            .WithDescription("Updates plan name, price, validity, activity, and sort order.")
            .Produces<CardPlanResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        plans.MapPatch("/{id:guid}/activate", async (
            Guid id,
            ICurrentUser currentUser,
            AppDbContext db,
            CancellationToken ct) =>
        {
            CardPlan? plan = await db.CardPlans
                .Include(item => item.Entitlements)
                .FirstOrDefaultAsync(item => item.Id == id, ct);
            if (plan is null)
            {
                return Results.NotFound();
            }

            bool wasInactive = !plan.IsActive;
            plan.IsActive = true;
            if (wasInactive)
            {
                db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                    AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                    "CardPlanActivated",
                    nameof(CardPlan),
                    plan.Id,
                    new { plan.Id, plan.CardPlanGroupId }));
            }

            await db.SaveChangesAsync(ct);
            return Results.Ok(ToPlan(plan));
        })
            .WithName("ActivateAdminCardPlan")
            .WithSummary("Activate a card plan")
            .WithDescription("Activates a plan and writes an audit entry only on a state change.")
            .Produces<CardPlanResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        plans.MapPatch("/{id:guid}/deactivate", async (
            Guid id,
            ICurrentUser currentUser,
            AppDbContext db,
            CancellationToken ct) =>
        {
            CardPlan? plan = await db.CardPlans
                .Include(item => item.Entitlements)
                .FirstOrDefaultAsync(item => item.Id == id, ct);
            if (plan is null)
            {
                return Results.NotFound();
            }

            bool wasActive = plan.IsActive;
            plan.IsActive = false;
            if (wasActive)
            {
                db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                    AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                    "CardPlanDeactivated",
                    nameof(CardPlan),
                    plan.Id,
                    new { plan.Id, plan.CardPlanGroupId }));
            }

            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        })
            .WithName("DeactivateAdminCardPlan")
            .WithSummary("Deactivate a card plan")
            .WithDescription("Soft-deactivates a plan and writes an audit entry only on a state change.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        plans.MapPost("/{id:guid}/duplicate", async (Guid id, AppDbContext db, CancellationToken ct) =>
        {
            return await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
            {
                CardPlan? source = await db.CardPlans
                    .Include(plan => plan.Entitlements)
                    .FirstOrDefaultAsync(plan => plan.Id == id, ct);
                if (source is null)
                {
                    return Results.NotFound();
                }

                var duplicate = new CardPlan
                {
                    CardPlanGroupId = source.CardPlanGroupId,
                    Name = $"{source.Name} Copy",
                    Price = source.Price,
                    ValidityDays = source.ValidityDays,
                    IsActive = false,
                    SortOrder = source.SortOrder
                };
                db.CardPlans.Add(duplicate);
                await db.SaveChangesAsync(ct);

                foreach (CardPlanEntitlement entitlement in source.Entitlements)
                {
                    db.CardPlanEntitlements.Add(new CardPlanEntitlement
                    {
                        CardPlanId = duplicate.Id,
                        Kind = entitlement.Kind,
                        Amount = entitlement.Amount,
                        CategoryId = entitlement.CategoryId,
                        ServiceCode = entitlement.ServiceCode
                    });
                }

                await db.SaveChangesAsync(ct);
                await db.Entry(duplicate).Collection(plan => plan.Entitlements).LoadAsync(ct);

                return Results.Created($"/api/admin/card-plans/{duplicate.Id}", ToPlan(duplicate));
            }, ct);
        })
            .WithName("DuplicateAdminCardPlan")
            .WithSummary("Duplicate a card plan and entitlements")
            .WithDescription("Creates an inactive copy with the source plan's entitlements.")
            .Produces<CardPlanResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status404NotFound);

        plans.MapDelete("/{id:guid}", async (
            Guid id,
            ICurrentUser currentUser,
            AppDbContext db,
            CancellationToken ct) =>
        {
            CardPlan? plan = await db.CardPlans.FirstOrDefaultAsync(
                item => item.Id == id, ct);
            if (plan is null)
            {
                return Results.NotFound();
            }

            bool wasActive = plan.IsActive;
            plan.IsActive = false;
            if (wasActive)
            {
                db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                    AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                    "CardPlanDeactivated",
                    nameof(CardPlan),
                    plan.Id,
                    new { plan.Id, plan.CardPlanGroupId }));
            }

            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        })
            .WithName("DeleteAdminCardPlan")
            .WithSummary("Deactivate a card plan")
            .WithDescription("Soft-deactivates a plan and writes an audit entry only on a state change.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        RouteGroupBuilder entitlements = plans.MapGroup("/{planId:guid}/entitlements");

        entitlements.MapPost("/", async (Guid planId, CardPlanEntitlementRequest request,
            AppDbContext db, CancellationToken ct) =>
        {
            CardPlan? plan = await db.CardPlans.FirstOrDefaultAsync(
                item => item.Id == planId, ct);
            if (plan is null)
            {
                return Results.NotFound();
            }

            await ValidateEntitlementAsync(request, db, ct);
            var entitlement = new CardPlanEntitlement
            {
                CardPlanId = planId,
                Kind = request.Kind,
                Amount = request.Amount,
                CategoryId = request.CategoryId,
                ServiceCode = request.ServiceCode
            };
            db.CardPlanEntitlements.Add(entitlement);
            await db.SaveChangesAsync(ct);
            return Results.Created(
                $"/api/admin/card-plans/{planId}/entitlements/{entitlement.Id}",
                ToEntitlement(entitlement));
        })
            .WithValidation<CardPlanEntitlementRequest>()
            .WithName("CreateAdminCardPlanEntitlement")
            .WithSummary("Add an entitlement to a card plan")
            .WithDescription("Adds an entitlement after validating its category or service scope.")
            .Produces<CardPlanEntitlementResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        entitlements.MapPut("/{entitlementId:guid}", async (
            Guid planId,
            Guid entitlementId,
            CardPlanEntitlementRequest request,
            AppDbContext db,
            CancellationToken ct) =>
        {
            CardPlanEntitlement? entitlement = await db.CardPlanEntitlements.FirstOrDefaultAsync(
                item => item.Id == entitlementId && item.CardPlanId == planId,
                ct);
            if (entitlement is null)
            {
                return Results.NotFound();
            }

            await ValidateEntitlementAsync(request, db, ct);
            entitlement.Kind = request.Kind;
            entitlement.Amount = request.Amount;
            entitlement.CategoryId = request.CategoryId;
            entitlement.ServiceCode = request.ServiceCode;
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToEntitlement(entitlement));
        })
            .WithValidation<CardPlanEntitlementRequest>()
            .WithName("UpdateAdminCardPlanEntitlement")
            .WithSummary("Update a card-plan entitlement")
            .WithDescription("Updates an entitlement belonging to the specified plan.")
            .Produces<CardPlanEntitlementResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        entitlements.MapDelete("/{entitlementId:guid}", async (
            Guid planId,
            Guid entitlementId,
            AppDbContext db,
            CancellationToken ct) =>
        {
            CardPlanEntitlement? entitlement = await db.CardPlanEntitlements.FirstOrDefaultAsync(
                item => item.Id == entitlementId && item.CardPlanId == planId,
                ct);
            if (entitlement is null)
            {
                return Results.NotFound();
            }

            int remainingCount = await db.CardPlanEntitlements.CountAsync(
                item => item.CardPlanId == planId && item.Id != entitlementId,
                ct);
            if (remainingCount == 0)
            {
                throw new AppException(
                    StatusCodes.Status400BadRequest,
                    "Entitlement required",
                    "A card plan must have at least one entitlement.");
            }

            db.CardPlanEntitlements.Remove(entitlement);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        })
            .WithName("DeleteAdminCardPlanEntitlement")
            .WithSummary("Remove a card-plan entitlement")
            .WithDescription("Removes an entitlement unless it is the plan's final entitlement.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task ValidateGroupRequestAsync(
        CardPlanGroupUpsertRequest request,
        AppDbContext db,
        CancellationToken ct)
    {
        if (request.Type == CardPlanGroupType.Category)
        {
            if (request.CategoryId is not { } categoryId ||
                !await db.Categories.AnyAsync(category => category.Id == categoryId, ct))
            {
                throw new AppException(
                    StatusCodes.Status400BadRequest,
                    "Invalid category",
                    "A category plan group must reference an existing category.");
            }
        }
    }

    private static async Task ValidateEntitlementsAsync(
        IReadOnlyList<CardPlanEntitlementRequest> entitlements,
        AppDbContext db,
        CancellationToken ct)
    {
        foreach (CardPlanEntitlementRequest entitlement in entitlements)
        {
            await ValidateEntitlementAsync(entitlement, db, ct);
        }
    }

    private static async Task ValidateEntitlementAsync(
        CardPlanEntitlementRequest entitlement,
        AppDbContext db,
        CancellationToken ct)
    {
        if (entitlement.CategoryId is { } categoryId &&
            !await db.Categories.AnyAsync(category => category.Id == categoryId, ct))
        {
            throw new AppException(
                StatusCodes.Status400BadRequest,
                "Invalid category",
                "Entitlement category does not exist.");
        }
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
