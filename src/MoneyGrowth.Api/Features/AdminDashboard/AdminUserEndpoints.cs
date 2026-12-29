using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Validation;

namespace MoneyGrowth.Api.Features.AdminDashboard;

public sealed class AdminUserEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder users = app.MapGroup("/api/admin/users")
            .RequireAuthorization(Policies.AdminOnly)
            .WithTags("Admin Users");

        users.MapGet("/", async (
            string? search,
            string? role,
            bool? isActive,
            int? page,
            int? pageSize,
            IAdminUserService service,
            CancellationToken ct) =>
            Results.Ok(await service.GetUsersAsync(
                search,
                role,
                isActive,
                page,
                pageSize,
                ct)))
            .WithName("GetAdminUsers")
            .WithSummary("Search and page users by role and active state")
            .WithDescription("Uses optional text, role, activity, and pagination filters.")
            .Produces<Common.Pagination.PagedResult<AdminUserResponse>>();

        users.MapGet("/{id:guid}", async (
            Guid id,
            IAdminUserService service,
            CancellationToken ct) =>
            Results.Ok(await service.GetUserAsync(id, ct)))
            .WithName("GetAdminUser")
            .WithSummary("Get a user's profile, card summary, and recent redemptions")
            .WithDescription("Returns profile and usage summaries without password or refresh-token credentials.")
            .Produces<AdminUserDetailsResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        users.MapPost("/{id:guid}/disable", async (
            Guid id,
            DisableUserRequest request,
            ICurrentUser currentUser,
            IAdminUserService service,
            CancellationToken ct) =>
        {
            await service.DisableAsync(
                AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                id,
                request,
                ct);
            return Results.NoContent();
        })
            .WithValidation<DisableUserRequest>()
            .WithName("DisableAdminManagedUser")
            .WithSummary("Disable a user, revoke refresh tokens, and immediately invalidate access tokens")
            .WithDescription("Rejects self-disable and disabling the final active administrator.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        users.MapPost("/{id:guid}/enable", async (
            Guid id,
            ICurrentUser currentUser,
            IAdminUserService service,
            CancellationToken ct) =>
        {
            await service.EnableAsync(
                AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                id,
                ct);
            return Results.NoContent();
        })
            .WithName("EnableAdminManagedUser")
            .WithSummary("Enable a previously disabled user")
            .WithDescription("Re-enables an account after an administrator-managed disable.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        users.MapPost("/{id:guid}/roles", async (
            Guid id,
            SetUserRolesRequest request,
            ICurrentUser currentUser,
            IAdminUserService service,
            CancellationToken ct) =>
            Results.Ok(await service.SetRolesAsync(
                AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                id,
                request,
                ct)))
            .WithValidation<SetUserRolesRequest>()
            .WithName("SetAdminManagedUserRoles")
            .WithSummary("Set User and Admin roles; Provider and Cashier remain managed by feature workflows")
            .WithDescription("Only User and Admin roles can be assigned by this endpoint.")
            .Produces<IReadOnlyList<string>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        users.MapPost("/{id:guid}/reset-password", async (
            Guid id,
            ICurrentUser currentUser,
            IAdminUserService service,
            CancellationToken ct) =>
            Results.Ok(await service.ResetPasswordAsync(
                AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                id,
                ct)))
            .WithName("ResetAdminManagedUserPassword")
            .WithSummary("Generate a one-time temporary password and force a password change")
            .WithDescription("Marks MustChangePassword and returns the temporary password once.")
            .Produces<ResetUserPasswordResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        users.MapGet("/{id:guid}/ledger", async (
            Guid id,
            int? page,
            int? pageSize,
            IAdminUserService service,
            CancellationToken ct) =>
            Results.Ok(await service.GetLedgerAsync(id, page, pageSize, ct)))
            .WithName("GetAdminUserLedger")
            .WithSummary("Get a user's wallet ledger with pagination")
            .WithDescription("Returns wallet ledger entries owned by the selected user.")
            .Produces<AdminUserLedgerResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }
}
