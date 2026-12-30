using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Pagination;
using MoneyGrowth.Api.Common.Security;
using MoneyGrowth.Api.Common.Validation;

namespace MoneyGrowth.Api.Features.Staff;

public sealed class ProviderStaffEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder provider = app.MapGroup("/api/provider")
            .RequireAuthorization(Policies.ProviderOnly)
            .WithTags("Provider Staff");

        provider.MapPost("/branches/{branchId:guid}/staff-accounts", async (
            Guid branchId,
            CreateStaffAccountRequest request,
            ICurrentUser currentUser,
            IStaffAccountService service,
            CancellationToken ct) =>
        {
            StaffAccountCreatedResponse created = await service.CreateAsProviderAsync(
                RequireUserId(currentUser),
                branchId,
                request,
                ct);
            return Results.Created("/api/provider/staff", created);
        })
            .RequireRateLimiting(RateLimitPolicies.ProviderStaffAccounts)
            .WithValidation<CreateStaffAccountRequest>()
            .WithName("CreateProviderStaffAccount")
            .WithSummary("Create a cashier or manager account for one of this provider's branches")
            .WithDescription("Returns the generated temporary password once. Returns 404 if the branch is outside the authenticated provider's ownership.")
            .Produces<StaffAccountCreatedResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        RouteGroupBuilder staff = provider.MapGroup("/staff");

        staff.MapGet("/", async (
            Guid? branchId,
            bool? isActive,
            int? page,
            int? pageSize,
            ICurrentUser currentUser,
            IStaffAccountService service,
            CancellationToken ct) =>
            Results.Ok(await service.GetProviderStaffAsync(
                RequireUserId(currentUser),
                branchId,
                isActive,
                page,
                pageSize,
                ct)))
            .WithName("GetProviderStaff")
            .WithSummary("List staff in this provider's branches")
            .WithDescription("Includes disabled staff unless isActive is given. Never returns passwords.")
            .Produces<PagedResult<ProviderStaffResponse>>();

        staff.MapPost("/{id:guid}/disable", async (
            Guid id,
            ICurrentUser currentUser,
            IStaffAccountService service,
            CancellationToken ct) =>
        {
            await service.DisableAsync(RequireUserId(currentUser), id, ct);
            return Results.NoContent();
        })
            .WithName("DisableProviderStaff")
            .WithSummary("Stop a staff member's redemption rights and sessions immediately")
            .WithDescription("Deactivates the person's assignments at this provider and revokes refresh tokens. An account that belongs only to this provider can no longer sign in.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        staff.MapPost("/{id:guid}/enable", async (
            Guid id,
            ICurrentUser currentUser,
            IStaffAccountService service,
            CancellationToken ct) =>
        {
            await service.EnableAsync(RequireUserId(currentUser), id, ct);
            return Results.NoContent();
        })
            .WithName("EnableProviderStaff")
            .WithSummary("Restore a staff member disabled by this provider")
            .WithDescription("Returns 409 if an administrator disabled the account or the person has another active assignment.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        staff.MapPost("/{id:guid}/reset-password", async (
            Guid id,
            ICurrentUser currentUser,
            IStaffAccountService service,
            CancellationToken ct) =>
            Results.Ok(await service.ResetPasswordAsync(RequireUserId(currentUser), id, ct)))
            .WithName("ResetProviderStaffPassword")
            .WithSummary("Generate a new temporary password for a staff member")
            .WithDescription("Marks MustChangePassword, revokes refresh tokens and returns the temporary password once. Returns 403 for accounts that do not belong only to this provider.")
            .Produces<StaffPasswordResetResponse>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
    }

    private static Guid RequireUserId(ICurrentUser currentUser)
        => currentUser.UserId ??
            throw new AppException(
                StatusCodes.Status401Unauthorized,
                "Unauthorized",
                "Not authenticated.");
}
