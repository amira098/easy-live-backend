using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Validation;

namespace MoneyGrowth.Api.Features.Settlements;

public sealed class AdminRedemptionEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder admin = app.MapGroup("/api/admin/redemptions")
            .RequireAuthorization(Policies.AdminOnly)
            .WithTags("Admin Redemptions");

        admin.MapPost("/{id:guid}/reverse", async (
            Guid id,
            ReverseRedemptionRequest request,
            ICurrentUser currentUser,
            IRedemptionReversalService reversals,
            CancellationToken ct) =>
        {
            Guid adminUserId = currentUser.UserId ??
                throw new AppException(
                    StatusCodes.Status401Unauthorized,
                    "Unauthorized",
                    "Not authenticated.");
            return Results.Ok(await reversals.ReverseAsync(adminUserId, id, request, ct));
        })
            .WithValidation<ReverseRedemptionRequest>()
            .WithName("ReverseRedemption")
            .WithSummary("Reverse a completed redemption and restore eligible balances")
            .WithDescription("Approved or paid settlement lines remain unchanged and create a future negative adjustment.")
            .Produces<ReverseRedemptionResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }
}
