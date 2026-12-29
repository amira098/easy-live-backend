using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Pagination;

namespace MoneyGrowth.Api.Features.Settlements;

public sealed class ProviderPortalEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder provider = app.MapGroup("/api/provider")
            .RequireAuthorization(Policies.ProviderOnly)
            .WithTags("Provider Portal");

        provider.MapGet("/transactions", async (
            Guid? branchId,
            Guid? cashierUserId,
            DateTimeOffset? from,
            DateTimeOffset? to,
            Domain.RedemptionStatus? status,
            int? page,
            int? pageSize,
            ICurrentUser currentUser,
            IProviderPortalService portal,
            CancellationToken ct) =>
        {
            Guid ownerUserId = RequireUserId(currentUser);
            return Results.Ok(await portal.GetTransactionsAsync(
                ownerUserId,
                branchId,
                cashierUserId,
                from,
                to,
                status,
                page,
                pageSize,
                ct));
        })
            .WithName("GetProviderTransactions")
            .WithSummary("List this provider's redemptions")
            .WithDescription("Provider identity is resolved from the authenticated user's OwnerUserId relationship.")
            .Produces<PagedResult<ProviderTransactionResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        provider.MapGet("/transactions/{id:guid}", async (
            Guid id,
            ICurrentUser currentUser,
            IProviderPortalService portal,
            CancellationToken ct) =>
        {
            Guid ownerUserId = RequireUserId(currentUser);
            return Results.Ok(await portal.GetTransactionAsync(ownerUserId, id, ct));
        })
            .WithName("GetProviderTransaction")
            .WithSummary("Get one transaction owned by this provider")
            .WithDescription("Returns 404 if the redemption is outside the authenticated provider's ownership.")
            .Produces<ProviderTransactionResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        provider.MapGet("/dashboard", async (
            ICurrentUser currentUser,
            IProviderPortalService portal,
            CancellationToken ct) =>
        {
            Guid ownerUserId = RequireUserId(currentUser);
            return Results.Ok(await portal.GetDashboardAsync(ownerUserId, ct));
        })
            .WithName("GetProviderDashboard")
            .WithSummary("Get provider redemption totals and rankings")
            .WithDescription("Dashboard date windows use Cairo calendar days; reversed redemptions are excluded.")
            .Produces<ProviderDashboardResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        provider.MapGet("/settlements", async (
            int? page,
            int? pageSize,
            ICurrentUser currentUser,
            IProviderPortalService portal,
            CancellationToken ct) =>
        {
            Guid ownerUserId = RequireUserId(currentUser);
            return Results.Ok(await portal.GetSettlementsAsync(ownerUserId, page, pageSize, ct));
        })
            .WithName("GetProviderSettlements")
            .WithSummary("List this provider's read-only settlements")
            .WithDescription("Uses the provider owner relationship resolved from the authenticated account.")
            .Produces<PagedResult<SettlementResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        provider.MapGet("/settlements/{id:guid}", async (
            Guid id,
            ICurrentUser currentUser,
            IProviderPortalService portal,
            CancellationToken ct) =>
        {
            Guid ownerUserId = RequireUserId(currentUser);
            return Results.Ok(await portal.GetSettlementAsync(ownerUserId, id, ct));
        })
            .WithName("GetProviderSettlement")
            .WithSummary("Get one settlement owned by this provider")
            .WithDescription("Returns 404 if the settlement is outside the authenticated provider's ownership.")
            .Produces<SettlementResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static Guid RequireUserId(ICurrentUser currentUser)
        => currentUser.UserId ??
            throw new AppException(
                StatusCodes.Status401Unauthorized,
                "Unauthorized",
                "Not authenticated.");
}
