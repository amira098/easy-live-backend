using Microsoft.AspNetCore.RateLimiting;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Security;
using MoneyGrowth.Api.Common.Validation;

namespace MoneyGrowth.Api.Features.Redemptions;

public sealed class RedemptionEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder userRedemptions = app.MapGroup("/api/redemptions")
            .WithTags("Redemptions");

        userRedemptions.MapPost("/qr", async (
            ICurrentUser currentUser,
            IRedemptionService redemptions,
            CancellationToken ct) =>
        {
            Guid userId = RequireUserId(currentUser);
            CreateRedemptionTokenResponse token = await redemptions.CreateTokenAsync(userId, ct);
            return Results.Created($"/api/redemptions/qr/{token.TokenId}/status", token);
        })
            .WithName("CreateRedemptionQr")
            .WithSummary("Create a single-use redemption QR token")
            .WithDescription("Returns a random QR token once; only its SHA-256 hash is stored.")
            .Produces<CreateRedemptionTokenResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        userRedemptions.MapGet("/qr/{tokenId:guid}/status", async (
            Guid tokenId,
            ICurrentUser currentUser,
            IRedemptionService redemptions,
            CancellationToken ct) =>
        {
            Guid userId = RequireUserId(currentUser);
            return Results.Ok(await redemptions.GetTokenStatusAsync(userId, tokenId, ct));
        })
            .WithName("GetRedemptionQrStatus")
            .WithSummary("Get the status of the current user's QR token")
            .WithDescription("Reports Active, Used, Cancelled, Locked, or Expired state for an owned token.")
            .Produces<RedemptionTokenStatusResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        RouteGroupBuilder cashier = app.MapGroup("/api/provider/redemptions")
            .RequireAuthorization(Policies.CashierOnly)
            .RequireRateLimiting(RateLimitPolicies.Cashier)
            .WithTags("Cashier Redemptions");

        cashier.MapPost("/scan", async (
            RedemptionTokenRequest request,
            ICurrentUser currentUser,
            IRedemptionService redemptions,
            CancellationToken ct) =>
        {
            Guid cashierUserId = RequireUserId(currentUser);
            return Results.Ok(await redemptions.ScanAsync(cashierUserId, request, ct));
        })
            .WithValidation<RedemptionTokenRequest>()
            .WithName("ScanRedemptionQr")
            .WithSummary("Scan a customer's redemption QR")
            .WithDescription("Returns customer display name and balances usable at the cashier's provider.")
            .Produces<RedemptionScanResponse>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        cashier.MapPost("/quote", async (
            RedemptionQuoteRequest request,
            ICurrentUser currentUser,
            IRedemptionService redemptions,
            CancellationToken ct) =>
        {
            Guid cashierUserId = RequireUserId(currentUser);
            return Results.Ok(await redemptions.QuoteAsync(cashierUserId, request, ct));
        })
            .WithValidation<RedemptionQuoteRequest>()
            .WithName("QuoteRedemption")
            .WithSummary("Preview item deductions without writing data")
            .WithDescription("Calculates eligible balances and deduction allocations without completing the redemption.")
            .Produces<RedemptionQuoteResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        cashier.MapPost("/confirm", async (
            ConfirmRedemptionRequest request,
            ICurrentUser currentUser,
            IRedemptionService redemptions,
            CancellationToken ct) =>
        {
            Guid cashierUserId = RequireUserId(currentUser);
            return Results.Ok(await redemptions.ConfirmAsync(cashierUserId, request, ct));
        })
            .WithValidation<ConfirmRedemptionRequest>()
            .WithName("ConfirmRedemption")
            .WithSummary("Atomically deduct balances and complete a redemption")
            .WithDescription("Idempotent per branch and key; replays return the original result.")
            .Produces<RedemptionResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status423Locked);
    }

    private static Guid RequireUserId(ICurrentUser currentUser)
        => currentUser.UserId ??
            throw new AppException(
                StatusCodes.Status401Unauthorized,
                "Unauthorized",
                "Not authenticated.");
}
