using Microsoft.AspNetCore.RateLimiting;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Security;

namespace MoneyGrowth.Api.Features.AdminDashboard;

public sealed class AdminReportEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder reports = app.MapGroup("/api/admin/reports")
            .RequireAuthorization(Policies.AdminOnly)
            .RequireRateLimiting(RateLimitPolicies.ReportExports)
            .WithTags("Admin Reports");

        reports.MapGet("/sales", async (
            AdminReportQuery query,
            ICurrentUser currentUser,
            IAdminReportingService service,
            CancellationToken ct) =>
        {
            AdminReportFilters filters = query.ToFilters();
            if (IsCsv(query.Format))
            {
                CsvExportFile csv = await service.PrepareCsvExportAsync(
                    "sales",
                    filters,
                    AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                    ct);
                return new CsvFileResult(csv);
            }

            EnsureJson(query.Format);
            return Results.Ok(await service.GetSalesAsync(filters, ct));
        })
            .WithName("GetAdminSalesReport")
            .WithSummary("Sales grouped by plan group, plan, category, and Cairo day")
            .WithDescription("Returns JSON or CSV; JSON totals cover the complete filtered result.")
            .Produces<AdminReportPage<SalesReportRow>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status200OK, contentType: "text/csv");

        reports.MapGet("/redemptions", async (
            AdminReportQuery query,
            ICurrentUser currentUser,
            IAdminReportingService service,
            CancellationToken ct) =>
        {
            AdminReportFilters filters = query.ToFilters();
            if (IsCsv(query.Format))
            {
                CsvExportFile csv = await service.PrepareCsvExportAsync(
                    "redemptions",
                    filters,
                    AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                    ct);
                return new CsvFileResult(csv);
            }

            EnsureJson(query.Format);
            return Results.Ok(await service.GetRedemptionsAsync(filters, ct));
        })
            .WithName("GetAdminRedemptionsReport")
            .WithSummary("Redemptions grouped by provider, branch, category, cashier, and Cairo day")
            .WithDescription("Returns JSON or CSV and can include or exclude reversed redemptions.")
            .Produces<AdminReportPage<RedemptionReportRow>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status200OK, contentType: "text/csv");

        reports.MapGet("/balances", async (
            AdminReportQuery query,
            ICurrentUser currentUser,
            IAdminReportingService service,
            CancellationToken ct) =>
        {
            AdminReportFilters filters = query.ToFilters();
            if (IsCsv(query.Format))
            {
                CsvExportFile csv = await service.PrepareCsvExportAsync(
                    "balances",
                    filters,
                    AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                    ct);
                return new CsvFileResult(csv);
            }

            EnsureJson(query.Format);
            return Results.Ok(await service.GetBalancesAsync(filters, ct));
        })
            .WithName("GetAdminBalancesReport")
            .WithSummary("Current outstanding balances by user and card")
            .WithDescription("Returns JSON or CSV and supports kind, category, minimum amount, and date filters.")
            .Produces<AdminReportPage<BalanceReportRow>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status200OK, contentType: "text/csv");

        reports.MapGet("/expiring-cards", async (
            AdminReportQuery query,
            ICurrentUser currentUser,
            IAdminReportingService service,
            CancellationToken ct) =>
        {
            AdminReportFilters filters = query.ToFilters();
            if (IsCsv(query.Format))
            {
                CsvExportFile csv = await service.PrepareCsvExportAsync(
                    "expiring-cards",
                    filters,
                    AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                    ct);
                return new CsvFileResult(csv);
            }

            EnsureJson(query.Format);
            return Results.Ok(await service.GetExpiringCardsAsync(filters, ct));
        })
            .WithName("GetAdminExpiringCardsReport")
            .WithSummary("Active cards with remaining balances expiring soon")
            .WithDescription("Uses an inclusive Cairo date range or a 1-to-365-day window for JSON or CSV export.")
            .Produces<AdminReportPage<ExpiringCardReportRow>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status200OK, contentType: "text/csv");

        reports.MapGet("/settlements-summary", async (
            AdminReportQuery query,
            ICurrentUser currentUser,
            IAdminReportingService service,
            CancellationToken ct) =>
        {
            AdminReportFilters filters = query.ToFilters();
            if (IsCsv(query.Format))
            {
                CsvExportFile csv = await service.PrepareCsvExportAsync(
                    "settlements-summary",
                    filters,
                    AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                    ct);
                return new CsvFileResult(csv);
            }

            EnsureJson(query.Format);
            return Results.Ok(await service.GetSettlementSummaryAsync(filters, ct));
        })
            .WithName("GetAdminSettlementsSummaryReport")
            .WithSummary("Settlement totals by provider and status")
            .WithDescription("Summarizes settlements whose periods overlap the selected Cairo range.")
            .Produces<AdminReportPage<SettlementSummaryReportRow>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status200OK, contentType: "text/csv");
    }

    private static bool IsCsv(string? format)
        => string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase);

    private static void EnsureJson(string? format)
    {
        if (!string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
        {
            throw new AppException(
                StatusCodes.Status400BadRequest,
                "Invalid report format",
                "format must be either json or csv.");
        }
    }

    internal sealed class CsvFileResult(CsvExportFile file) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.ContentType = "text/csv; charset=utf-8";
            httpContext.Response.Headers["Content-Disposition"] = $"attachment; filename=\"{file.FileName}\"";
            await file.WriteAsync(httpContext.Response.Body, httpContext.RequestAborted);
        }
    }
}
