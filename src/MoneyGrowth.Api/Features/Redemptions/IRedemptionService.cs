namespace MoneyGrowth.Api.Features.Redemptions;

public interface IRedemptionService
{
    Task<CreateRedemptionTokenResponse> CreateTokenAsync(Guid userId, CancellationToken ct);
    Task<RedemptionTokenStatusResponse> GetTokenStatusAsync(Guid userId, Guid tokenId, CancellationToken ct);
    Task<RedemptionScanResponse> ScanAsync(Guid cashierUserId, RedemptionTokenRequest request, CancellationToken ct);
    Task<RedemptionQuoteResponse> QuoteAsync(Guid cashierUserId, RedemptionQuoteRequest request, CancellationToken ct);
    Task<RedemptionResponse> ConfirmAsync(Guid cashierUserId, ConfirmRedemptionRequest request, CancellationToken ct);
}
