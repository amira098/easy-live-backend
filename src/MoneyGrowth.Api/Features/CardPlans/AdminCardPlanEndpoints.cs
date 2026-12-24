using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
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
        });

        groups.MapGet("/{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) =>
        {
            CardPlanGroup? group = await db.CardPlanGroups.FirstOrDefaultAsync(
                item => item.Id == id, ct);
            return group is null ? Results.NotFound() : Results.Ok(ToGroup(group));
        });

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
            .WithValidation<CardPlanGroupUpsertRequest>();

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
            .WithValidation<CardPlanGroupUpsertRequest>();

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
        });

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
        });

        plans.MapGet("/{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) =>
        {
            CardPlan? plan = await db.CardPlans
                .Include(item => item.Entitlements)
                .FirstOrDefaultAsync(item => item.Id == id, ct);
            return plan is null ? Results.NotFound() : Results.Ok(ToPlan(plan));
        });

        plans.MapPost("/", async (CreateCardPlanRequest request,
            AppDbContext db, CancellationToken ct) =>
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

            await using IDbContextTransaction transaction =
                await db.Database.BeginTransactionAsync(ct);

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
            await transaction.CommitAsync(ct);
            await db.Entry(plan).Collection(item => item.Entitlements).LoadAsync(ct);

            return Results.Created($"/api/admin/card-plans/{plan.Id}", ToPlan(plan));
        })
            .WithValidation<CreateCardPlanRequest>();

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
            .WithValidation<UpdateCardPlanRequest>();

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
        });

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
        });

        plans.MapPost("/{id:guid}/duplicate", async (Guid id, AppDbContext db, CancellationToken ct) =>
        {
            CardPlan? source = await db.CardPlans
                .Include(plan => plan.Entitlements)
                .FirstOrDefaultAsync(plan => plan.Id == id, ct);
            if (source is null)
            {
                return Results.NotFound();
            }

            await using IDbContextTransaction transaction =
                await db.Database.BeginTransactionAsync(ct);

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
            await transaction.CommitAsync(ct);
            await db.Entry(duplicate).Collection(plan => plan.Entitlements).LoadAsync(ct);

            return Results.Created($"/api/admin/card-plans/{duplicate.Id}", ToPlan(duplicate));
        });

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
        });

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
            .WithValidation<CardPlanEntitlementRequest>();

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
            .WithValidation<CardPlanEntitlementRequest>();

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
        });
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
