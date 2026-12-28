using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Validation;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.AdminDashboard;
using MoneyGrowth.Api.Features.Settlements;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.Catalog;

public sealed class AdminCatalogEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder admin = app.MapGroup("/api/admin")
            .RequireAuthorization(Policies.AdminOnly)
            .WithTags("Admin Catalog");

        RouteGroupBuilder categories = admin.MapGroup("/categories");

        categories.MapGet("/", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.Categories
                .OrderBy(category => category.SortOrder)
                .ThenBy(category => category.Name)
                .Select(category => ToCategory(category))
                .ToListAsync(ct)));

        categories.MapGet("/{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) =>
        {
            Category? category = await db.Categories.FirstOrDefaultAsync(item => item.Id == id, ct);
            return category is null
                ? Results.NotFound()
                : Results.Ok(ToCategory(category));
        });

        categories.MapPost("/", async (
            CategoryUpsertRequest request,
            AppDbContext db,
            CancellationToken ct) =>
        {
            if (await db.Categories.AnyAsync(category => category.Name == request.Name, ct))
            {
                throw new ConflictException("A category with this name already exists.");
            }

            var category = new Category
            {
                Name = request.Name,
                NameAr = request.NameAr,
                IconUrl = request.IconUrl,
                SortOrder = request.SortOrder,
                IsActive = request.IsActive
            };
            db.Categories.Add(category);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/admin/categories/{category.Id}", ToCategory(category));
        })
            .WithValidation<CategoryUpsertRequest>();

        categories.MapPut("/{id:guid}", async (
            Guid id,
            CategoryUpsertRequest request,
            ICurrentUser currentUser,
            AppDbContext db,
            CancellationToken ct) =>
        {
            Category? category = await db.Categories.FirstOrDefaultAsync(item => item.Id == id, ct);
            if (category is null)
            {
                return Results.NotFound();
            }

            if (await db.Categories.AnyAsync(item => item.Id != id && item.Name == request.Name, ct))
            {
                throw new ConflictException("A category with this name already exists.");
            }

            bool isBeingDisabled = category.IsActive && !request.IsActive;
            category.Name = request.Name;
            category.NameAr = request.NameAr;
            category.IconUrl = request.IconUrl;
            category.SortOrder = request.SortOrder;
            category.IsActive = request.IsActive;
            if (isBeingDisabled)
            {
                db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                    AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                    "CategoryDisabled",
                    nameof(Category),
                    category.Id,
                    new { category.Id }));
            }

            await db.SaveChangesAsync(ct);
            return Results.Ok(ToCategory(category));
        })
            .WithValidation<CategoryUpsertRequest>();

        categories.MapDelete("/{id:guid}", async (
            Guid id,
            ICurrentUser currentUser,
            AppDbContext db,
            CancellationToken ct) =>
        {
            Category? category = await db.Categories.FirstOrDefaultAsync(item => item.Id == id, ct);
            if (category is null)
            {
                return Results.NotFound();
            }

            bool wasActive = category.IsActive;
            category.IsActive = false;
            if (wasActive)
            {
                db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                    AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                    "CategoryDisabled",
                    nameof(Category),
                    category.Id,
                    new { category.Id }));
            }

            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        RouteGroupBuilder providers = admin.MapGroup("/providers");

        providers.MapGet("/", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.Providers
                .OrderBy(provider => provider.Name)
                .Select(provider => ToProvider(provider))
                .ToListAsync(ct)));

        providers.MapGet("/{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) =>
        {
            Provider? provider = await db.Providers.FirstOrDefaultAsync(item => item.Id == id, ct);
            return provider is null
                ? Results.NotFound()
                : Results.Ok(ToProvider(provider));
        });

        providers.MapPost("/", async (
            CreateProviderRequest request,
            ICurrentUser currentUser,
            AppDbContext db,
            UserManager<AppUser> userManager,
            CancellationToken ct) =>
        {
            if (!await db.Categories.AnyAsync(category => category.Id == request.CategoryId, ct))
            {
                throw new AppException(StatusCodes.Status400BadRequest, "Invalid category", "Category does not exist.");
            }

            if (await userManager.FindByEmailAsync(request.OwnerEmail) is not null ||
                await db.Providers.AnyAsync(provider => provider.Name == request.Name, ct))
            {
                throw new ConflictException("A provider or owner account with these details already exists.");
            }

            string temporaryPassword = TemporaryPasswordGenerator.Generate();
            var owner = new AppUser
            {
                UserName = request.OwnerEmail,
                Email = request.OwnerEmail,
                EmailConfirmed = true,
                MustChangePassword = true,
                DisplayName = request.Name
            };

            IdentityResult ownerCreated = await userManager.CreateAsync(owner, temporaryPassword);
            if (!ownerCreated.Succeeded)
            {
                throw new AppException(
                    StatusCodes.Status400BadRequest,
                    "Provider owner creation failed",
                    string.Join(" ", ownerCreated.Errors.Select(error => error.Description)));
            }

            IdentityResult roleAdded = await userManager.AddToRoleAsync(owner, Roles.Provider);
            if (!roleAdded.Succeeded)
            {
                throw new AppException(
                    StatusCodes.Status400BadRequest,
                    "Provider role assignment failed",
                    string.Join(" ", roleAdded.Errors.Select(error => error.Description)));
            }

            var provider = new Provider
            {
                CategoryId = request.CategoryId,
                Name = request.Name,
                LogoUrl = request.LogoUrl,
                OwnerUserId = owner.Id,
                CommissionPercent = request.CommissionPercent,
                IsActive = request.IsActive
            };
            db.Providers.Add(provider);
            db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                "ProviderOwnerCreated",
                nameof(AppUser),
                owner.Id,
                new
                {
                    OwnerUserId = owner.Id,
                    MustChangePassword = true,
                    TemporaryPasswordGenerated = true
                }));
            await db.SaveChangesAsync(ct);

            return Results.Created(
                $"/api/admin/providers/{provider.Id}",
                ToProvider(provider, temporaryPassword));
        })
            .WithValidation<CreateProviderRequest>();

        providers.MapPut("/{id:guid}", async (
            Guid id,
            UpdateProviderRequest request,
            ICurrentUser currentUser,
            AppDbContext db,
            CancellationToken ct) =>
        {
            Provider? provider = await db.Providers.FirstOrDefaultAsync(item => item.Id == id, ct);
            if (provider is null)
            {
                return Results.NotFound();
            }

            if (!await db.Categories.AnyAsync(category => category.Id == request.CategoryId, ct))
            {
                throw new AppException(StatusCodes.Status400BadRequest, "Invalid category", "Category does not exist.");
            }

            if (await db.Providers.AnyAsync(item => item.Id != id && item.Name == request.Name, ct))
            {
                throw new ConflictException("A provider with this name already exists.");
            }

            bool isBeingDisabled = provider.IsActive && !request.IsActive;
            provider.CategoryId = request.CategoryId;
            provider.Name = request.Name;
            provider.LogoUrl = request.LogoUrl;
            provider.CommissionPercent = request.CommissionPercent;
            provider.IsActive = request.IsActive;
            if (isBeingDisabled)
            {
                db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                    AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                    "ProviderDisabled",
                    nameof(Provider),
                    provider.Id,
                    new { provider.Id }));
            }

            await db.SaveChangesAsync(ct);
            return Results.Ok(ToProvider(provider));
        })
            .WithValidation<UpdateProviderRequest>();

        providers.MapDelete("/{id:guid}", async (
            Guid id,
            ICurrentUser currentUser,
            AppDbContext db,
            CancellationToken ct) =>
        {
            Provider? provider = await db.Providers.FirstOrDefaultAsync(item => item.Id == id, ct);
            if (provider is null)
            {
                return Results.NotFound();
            }

            bool wasActive = provider.IsActive;
            provider.IsActive = false;
            if (wasActive)
            {
                db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                    AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                    "ProviderDisabled",
                    nameof(Provider),
                    provider.Id,
                    new { provider.Id }));
            }

            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        RouteGroupBuilder branches = providers.MapGroup("/{providerId:guid}/branches");

        branches.MapGet("/", async (Guid providerId, AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.Branches
                .Where(branch => branch.ProviderId == providerId)
                .OrderBy(branch => branch.Name)
                .Select(branch => ToBranch(branch))
                .ToListAsync(ct)));

        branches.MapPost("/", async (
            Guid providerId,
            CreateBranchRequest request,
            AppDbContext db,
            CancellationToken ct) =>
        {
            if (!await db.Providers.AnyAsync(provider => provider.Id == providerId, ct))
            {
                return Results.NotFound();
            }

            var branch = new Branch
            {
                ProviderId = providerId,
                Name = request.Name,
                Address = request.Address,
                Latitude = request.Latitude,
                Longitude = request.Longitude,
                IsActive = request.IsActive
            };
            db.Branches.Add(branch);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/admin/providers/{providerId}/branches/{branch.Id}", ToBranch(branch));
        })
            .WithValidation<CreateBranchRequest>();

        branches.MapPut("/{branchId:guid}", async (
            Guid providerId,
            Guid branchId,
            UpdateBranchRequest request,
            ICurrentUser currentUser,
            AppDbContext db,
            CancellationToken ct) =>
        {
            Branch? branch = await db.Branches.FirstOrDefaultAsync(
                item => item.Id == branchId && item.ProviderId == providerId,
                ct);
            if (branch is null)
            {
                return Results.NotFound();
            }

            bool isBeingDisabled = branch.IsActive && !request.IsActive;
            branch.Name = request.Name;
            branch.Address = request.Address;
            branch.Latitude = request.Latitude;
            branch.Longitude = request.Longitude;
            branch.IsActive = request.IsActive;
            if (isBeingDisabled)
            {
                db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                    AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                    "BranchDisabled",
                    nameof(Branch),
                    branch.Id,
                    new { branch.Id, branch.ProviderId }));
            }

            await db.SaveChangesAsync(ct);
            return Results.Ok(ToBranch(branch));
        })
            .WithValidation<UpdateBranchRequest>();

        branches.MapDelete("/{branchId:guid}", async (
            Guid providerId,
            Guid branchId,
            ICurrentUser currentUser,
            AppDbContext db,
            CancellationToken ct) =>
        {
            Branch? branch = await db.Branches.FirstOrDefaultAsync(
                item => item.Id == branchId && item.ProviderId == providerId,
                ct);
            if (branch is null)
            {
                return Results.NotFound();
            }

            bool wasActive = branch.IsActive;
            branch.IsActive = false;
            if (wasActive)
            {
                db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                    AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                    "BranchDisabled",
                    nameof(Branch),
                    branch.Id,
                    new { branch.Id, branch.ProviderId }));
            }

            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        admin.MapPost("/staff", async (
            AssignStaffRequest request,
            AppDbContext db,
            UserManager<AppUser> userManager,
            CancellationToken ct) =>
        {
            AppUser? user = await userManager.FindByIdAsync(request.UserId.ToString());
            if (user is null)
            {
                return Results.NotFound();
            }

            if (!await db.Branches.AnyAsync(branch => branch.Id == request.BranchId, ct))
            {
                return Results.NotFound();
            }

            if (!await userManager.IsInRoleAsync(user, Roles.Cashier))
            {
                IdentityResult roleResult = await userManager.AddToRoleAsync(user, Roles.Cashier);
                if (!roleResult.Succeeded)
                {
                    throw new AppException(
                        StatusCodes.Status500InternalServerError,
                        "Staff role assignment failed",
                        "The cashier authorization role could not be assigned.");
                }
            }

            StaffMember? existing = await db.StaffMembers.FirstOrDefaultAsync(
                member => member.UserId == request.UserId && member.BranchId == request.BranchId,
                ct);

            if (existing is not null)
            {
                existing.Role = request.Role;
                existing.IsActive = true;
                await db.SaveChangesAsync(ct);
                return Results.Ok(ToStaff(existing));
            }

            var staff = new StaffMember
            {
                UserId = request.UserId,
                BranchId = request.BranchId,
                Role = request.Role,
                IsActive = true
            };
            db.StaffMembers.Add(staff);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/admin/staff/{staff.Id}", ToStaff(staff));
        })
            .WithValidation<AssignStaffRequest>();

        admin.MapDelete("/staff/{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) =>
        {
            StaffMember? staff = await db.StaffMembers.FirstOrDefaultAsync(member => member.Id == id, ct);
            if (staff is null)
            {
                return Results.NotFound();
            }

            staff.IsActive = false;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    private static CategoryResponse ToCategory(Category category)
        => new(category.Id, category.Name, category.NameAr, category.IconUrl,
            category.SortOrder, category.IsActive, category.CreatedAt, category.UpdatedAt);

    private static ProviderResponse ToProvider(Provider provider, string? temporaryPassword = null)
        => new(provider.Id, provider.CategoryId, provider.Name, provider.LogoUrl, provider.OwnerUserId,
            provider.CommissionPercent, provider.IsActive, provider.CreatedAt, provider.UpdatedAt,
            temporaryPassword);

    private static BranchResponse ToBranch(Branch branch)
        => new(branch.Id, branch.ProviderId, branch.Name, branch.Address, branch.Latitude,
            branch.Longitude, branch.IsActive, branch.CreatedAt, branch.UpdatedAt);

    private static StaffMemberResponse ToStaff(StaffMember staff)
        => new(staff.Id, staff.UserId, staff.BranchId, staff.Role, staff.IsActive,
            staff.CreatedAt, staff.UpdatedAt);

}
