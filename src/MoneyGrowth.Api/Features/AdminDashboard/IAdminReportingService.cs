namespace MoneyGrowth.Api.Features.AdminDashboard;

public interface IAdminReportingService
{
    Task<AdminDashboardResponse> GetDashboardAsync(
        DateOnly? from,
        DateOnly? to,
        int? topLimit,
        CancellationToken ct);

    Task<AdminReportPage<SalesReportRow>> GetSalesAsync(
        AdminReportFilters filters,
        CancellationToken ct);

    Task<AdminReportPage<RedemptionReportRow>> GetRedemptionsAsync(
        AdminReportFilters filters,
        CancellationToken ct);

    Task<AdminReportPage<BalanceReportRow>> GetBalancesAsync(
        AdminReportFilters filters,
        CancellationToken ct);

    Task<AdminReportPage<ExpiringCardReportRow>> GetExpiringCardsAsync(
        AdminReportFilters filters,
        CancellationToken ct);

    Task<AdminReportPage<SettlementSummaryReportRow>> GetSettlementSummaryAsync(
        AdminReportFilters filters,
        CancellationToken ct);

    Task<CsvExportFile> PrepareCsvExportAsync(
        string reportName,
        AdminReportFilters filters,
        Guid adminUserId,
        CancellationToken ct);
}

public sealed record CsvExportFile(
    string FileName,
    Func<Stream, CancellationToken, Task> WriteAsync);
