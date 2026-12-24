using MoneyGrowth.Api.Common.Pagination;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.Settlements;

public interface ISettlementService
{
    Task<SettlementResponse> GenerateAsync(
        Guid adminUserId,
        GenerateSettlementRequest request,
        CancellationToken ct);

    Task<PagedResult<SettlementResponse>> GetAllAsync(
        Guid? providerId,
        SettlementStatus? status,
        DateOnly? periodStart,
        DateOnly? periodEnd,
        int? page,
        int? pageSize,
        CancellationToken ct);

    Task<SettlementResponse> GetByIdAsync(Guid settlementId, CancellationToken ct);
    Task<SettlementResponse> ApproveAsync(Guid adminUserId, Guid settlementId, CancellationToken ct);
    Task<SettlementResponse> PayAsync(
        Guid adminUserId,
        Guid settlementId,
        PaySettlementRequest request,
        CancellationToken ct);
    Task DeleteDraftAsync(Guid adminUserId, Guid settlementId, CancellationToken ct);
    Task<SettlementCsvResponse> ExportAsync(Guid settlementId, CancellationToken ct);
}

public sealed record SettlementCsvResponse(byte[] Content, string FileName);
