using MoneyGrowth.Api.Common.Pagination;

namespace MoneyGrowth.Api.Features.Settlements;

public interface IProviderPortalService
{
    Task<PagedResult<ProviderTransactionResponse>> GetTransactionsAsync(
        Guid ownerUserId,
        Guid? branchId,
        Guid? cashierUserId,
        DateTimeOffset? from,
        DateTimeOffset? to,
        Domain.RedemptionStatus? status,
        int? page,
        int? pageSize,
        CancellationToken ct);

    Task<ProviderTransactionResponse> GetTransactionAsync(
        Guid ownerUserId,
        Guid transactionId,
        CancellationToken ct);

    Task<ProviderDashboardResponse> GetDashboardAsync(Guid ownerUserId, CancellationToken ct);

    Task<PagedResult<SettlementResponse>> GetSettlementsAsync(
        Guid ownerUserId,
        int? page,
        int? pageSize,
        CancellationToken ct);

    Task<SettlementResponse> GetSettlementAsync(
        Guid ownerUserId,
        Guid settlementId,
        CancellationToken ct);
}
