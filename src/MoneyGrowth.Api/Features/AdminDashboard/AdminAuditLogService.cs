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

        (int normalizedPage, int normalizedSize) = Paging.Normalize(page, pageSize);
        bool sqlite = string.Equals(
            db.Database.ProviderName,
            "Microsoft.EntityFrameworkCore.Sqlite",
            StringComparison.Ordinal);
        if (!sqlite)
        {
            if (range is { } selectedRange)
            {
                query = query.Where(log =>
                    log.CreatedAt >= selectedRange.UtcPeriod.Start &&
                    log.CreatedAt < selectedRange.UtcPeriod.End);
            }

            int totalCount = await query.CountAsync(ct);
            List<AdminAuditLog> pageLogs = await query
                .OrderByDescending(log => log.CreatedAt)
                .Skip((int)Math.Min((long)(normalizedPage - 1) * normalizedSize, int.MaxValue))
                .Take(normalizedSize)
                .ToListAsync(ct);
            List<AdminAuditLogResponse> pageItems = pageLogs.Select(ToResponse).ToList();
            return new PagedResult<AdminAuditLogResponse>(
                pageItems,
                normalizedPage,
                normalizedSize,
                totalCount);
        }

        List<AdminAuditLog> allMatching = await query.ToListAsync(ct);
        if (range is { } sqliteRange)
        {
            allMatching = allMatching
                .Where(log => log.CreatedAt >= sqliteRange.UtcPeriod.Start &&
                    log.CreatedAt < sqliteRange.UtcPeriod.End)
                .ToList();
        }

        List<AdminAuditLogResponse> sorted = allMatching
            .OrderByDescending(log => log.CreatedAt)
            .Select(ToResponse)
            .ToList();
        return new PagedResult<AdminAuditLogResponse>(
            sorted
                .Skip((normalizedPage - 1) * normalizedSize)
                .Take(normalizedSize)
                .ToList(),
            normalizedPage,
            normalizedSize,
            sorted.Count);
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
