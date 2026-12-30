using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Security;
using MoneyGrowth.Api.Common.Validation;

namespace MoneyGrowth.Api.Features.AdminDashboard;

public sealed class AdminDashboardEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder admin = app.MapGroup("/api/admin")
            .RequireAuthorization(Policies.AdminOnly)
            .WithTags("Admin Dashboard");

        admin.MapGet("/dashboard", async (
            DateOnly? from,
            DateOnly? to,
            int? topLimit,
            IAdminReportingService reports,
            CancellationToken ct) =>
            Results.Ok(await reports.GetDashboardAsync(from, to, topLimit, ct)))
            .RequireRateLimiting(RateLimitPolicies.AdminReports)
            .WithName("GetAdminDashboard")
            .WithSummary("Get admin metrics, top lists, and outstanding liability")
            .WithDescription("Date metrics use inclusive Africa/Cairo calendar dates; liability and expiring-card metrics are current snapshots.")
            .Produces<AdminDashboardResponse>();

        RouteGroupBuilder sections = admin.MapGroup("/dashboard/sections");
        sections.MapGet("/", async (
            bool? includeDisabled,
            IDashboardSectionService service,
            CancellationToken ct) =>
            Results.Ok(await service.GetAsync(includeDisabled ?? false, ct)))
            .WithName("GetAdminDashboardSections")
            .WithSummary("List dashboard sections in display order")
            .WithDescription("Optionally includes disabled sections; stable section keys and kinds cannot be edited.")
            .Produces<IReadOnlyList<DashboardSectionResponse>>();

        sections.MapPut("/{id:guid}", async (
            Guid id,
            DashboardSectionUpdateRequest request,
            ICurrentUser currentUser,
            IDashboardSectionService service,
            CancellationToken ct) =>
            Results.Ok(await service.UpdateAsync(
                RequireAdminUserId(currentUser),
                id,
                request,
                ct)))
            .WithValidation<DashboardSectionUpdateRequest>()
            .WithName("UpdateAdminDashboardSection")
            .WithSummary("Edit a section title, enabled state, or sort order")
            .WithDescription("Updates mutable presentation fields only for the selected dashboard section.")
            .Produces<DashboardSectionResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    internal static Guid RequireAdminUserId(ICurrentUser currentUser)
        => currentUser.UserId ??
            throw new Common.Errors.AppException(
                StatusCodes.Status401Unauthorized,
                "Unauthorized",
                "Not authenticated.");
}
