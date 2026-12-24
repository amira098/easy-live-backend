namespace MoneyGrowth.Api.Features.Settlements;

public interface IRedemptionReversalService
{
    Task<ReverseRedemptionResponse> ReverseAsync(
        Guid adminUserId,
        Guid redemptionId,
        ReverseRedemptionRequest request,
        CancellationToken ct);
}
