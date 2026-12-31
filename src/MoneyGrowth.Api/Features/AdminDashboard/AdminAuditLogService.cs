using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Pagination;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.AdminDashboard;

public sealed class AdminAuditLogService(
    AppDbContext db,
    TimeProvider timeProvider) : IAdminAuditLogService
{
    public async Task<PagedResult<AdminAuditLogResponse>> GetAsync(
        Guid? adminUserId,
        string? action,
        string? entityType,
        Guid? entityId,
        DateOnly? from,
        DateOnly? to,
        int? page,
        int? pageSize,
        CancellationToken ct)
    {
        ReportDateRange? range = ReportDateRange.ResolveOptional(from, to, timeProvider);
        IQueryable<AdminAuditLog> query = db.AdminAuditLogs.AsNoTracking();
        if (adminUserId is { } selectedAdmin)
        {
            query = query.Where(log => log.AdminUserId == selectedAdmin);
        }

        if (!string.IsNullOrWhiteSpace(action))
        {
            query = query.Where(log => log.Action == action.Trim());
        }

        if (!string.IsNullOrWhiteSpace(entityType))
        {
            query = query.Where(log => log.EntityType == entityType.Trim());
        }

        if (entityId is { } selectedEntity)
        {
            query = query.Where(log => log.EntityId == selectedEntity);
        }

        if (range is { } selectedRange)
        {
            query = query.Where(log =>
                log.CreatedAt >= selectedRange.UtcPeriod.Start &&
                log.CreatedAt < selectedRange.UtcPeriod.End);
        }

        PagedResult<AdminAuditLog> logs = await query
            .OrderByDescending(log => log.CreatedAt)
            .ThenByDescending(log => log.Id)
            .ToPagedResultAsync(page, pageSize, ct);
        return logs.Map(ToResponse);
    }

    private static AdminAuditLogResponse ToResponse(AdminAuditLog log)
        => new(
            log.Id,
            log.AdminUserId,
            log.Action,
            log.EntityType,
            log.EntityId,
            log.DetailsJson,
            log.CreatedAt);
}
