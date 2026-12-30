using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Security;
using MoneyGrowth.Api.Common.Validation;
using MoneyGrowth.Api.Features.AdminDashboard;

namespace MoneyGrowth.Api.Features.Staff;

public sealed class AdminStaffAccountEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/admin/branches/{branchId:guid}/staff-accounts", async (
            Guid branchId,
            CreateStaffAccountRequest request,
            ICurrentUser currentUser,
            IStaffAccountService service,
            CancellationToken ct) =>
        {
            StaffAccountCreatedResponse created = await service.CreateAsAdminAsync(
                AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                branchId,
                request,
                ct);
            return Results.Created($"/api/admin/users/{created.UserId}", created);
        })
            .RequireAuthorization(Policies.AdminOnly)
            .RequireRateLimiting(RateLimitPolicies.AdminStaffAccounts)
            .WithValidation<CreateStaffAccountRequest>()
            .WithTags("Admin Staff")
            .WithName("CreateAdminStaffAccount")
            .WithSummary("Create a cashier or manager account for a branch")
            .WithDescription("Creates a new user assigned to the branch and returns the generated temporary password once. The user must change it at first login.")
            .Produces<StaffAccountCreatedResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
    }
}
