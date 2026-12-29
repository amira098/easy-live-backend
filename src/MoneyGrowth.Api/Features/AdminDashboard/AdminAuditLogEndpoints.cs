using Microsoft.AspNetCore.RateLimiting;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Security;

namespace MoneyGrowth.Api.Features.AdminDashboard;

public sealed class AdminAuditLogEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/admin/audit-logs", async (
            Guid? adminUserId,
            string? action,
            string? entityType,
            Guid? entityId,
            DateOnly? from,
            DateOnly? to,
            int? page,
            int? pageSize,
            IAdminAuditLogService service,
            CancellationToken ct) =>
            Results.Ok(await service.GetAsync(
                adminUserId,
                action,
                entityType,
                entityId,
                from,
                to,
                page,
                pageSize,
                ct)))
            .RequireAuthorization(Policies.AdminOnly)
            .RequireRateLimiting(RateLimitPolicies.ReportExports)
            .WithTags("Admin Audit")
            .WithName("GetAdminAuditLogs")
            .WithSummary("Search the immutable admin audit log")
            .WithDescription("Filters audit entries by administrator, action, entity, date range, and pagination.")
            .Produces<Common.Pagination.PagedResult<AdminAuditLogResponse>>();
    }
}
