using MoneyGrowth.Api.Common.Pagination;

namespace MoneyGrowth.Api.Features.AdminDashboard;

public interface IAdminAuditLogService
{
    Task<PagedResult<AdminAuditLogResponse>> GetAsync(
        Guid? adminUserId,
        string? action,
        string? entityType,
        Guid? entityId,
        DateOnly? from,
        DateOnly? to,
        int? page,
        int? pageSize,
        CancellationToken ct);
}
