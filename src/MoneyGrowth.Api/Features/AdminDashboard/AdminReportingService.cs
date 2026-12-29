using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MoneyGrowth.Api.Common.Csv;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Pagination;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.Settlements;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.AdminDashboard;

public sealed class AdminReportingService(
    AppDbContext db,
    TimeProvider timeProvider,
    IOptions<ReportsSettings> settings) : IAdminReportingService
{
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    public async Task<AdminDashboardResponse> GetDashboardAsync(
        DateOnly? from,
        DateOnly? to,
        int? topLimit,
        CancellationToken ct)
    {
        int limit = topLimit ?? 5;
        if (limit is < 1 or > 20)
        {
            throw new AppException(
                StatusCodes.Status400BadRequest,
                "Invalid topLimit",
                "topLimit must be between 1 and 20.");
        }

        ReportDateRange range = ReportDateRange.Resolve(from, to, timeProvider);
        DateTimeOffset now = timeProvider.GetUtcNow();
        int newUsers = await CountUsersInRangeAsync(range, ct);
        PendingSalesMetric pendingSales = await GetPendingSalesAsync(range, ct);

        int activatedCardCount = 0;
        decimal revenue = 0m;
        var plans = new Dictionary<Guid, PlanAggregate>();
        await foreach (SalesReportRow row in EnumerateSalesRowsAsync(range, ct)
            .WithCancellation(ct))
        {
            activatedCardCount += row.ActivatedCardCount;
            revenue += row.Revenue;
            if (plans.TryGetValue(row.PlanId, out PlanAggregate? aggregate))
            {
                plans[row.PlanId] = aggregate with
                {
                    ActivatedCardCount = aggregate.ActivatedCardCount + row.ActivatedCardCount,
                    Revenue = aggregate.Revenue + row.Revenue
                };
            }
            else
            {
                plans.Add(row.PlanId, new PlanAggregate(
                    row.PlanId,
                    row.PlanName,
                    row.ActivatedCardCount,
                    row.Revenue));
            }
        }

        var providers = new Dictionary<Guid, ProviderAggregate>();
        var categories = new Dictionary<Guid, CategoryAggregate>();
        var redemptionMetrics = new RedemptionMetricAccumulator();
        await foreach (RedemptionReportRow row in EnumerateRedemptionRowsAsync(
            CreateExecution("redemptions", new AdminReportFilters(
                range.From,
                range.To,
                1,
                1)),
            includeReversed: false,
            providerId: null,
            branchId: null,
            categoryId: null,
            cashierUserId: null,
            status: null,
            ct).WithCancellation(ct))
        {
            if (AdminDashboardMetricCalculator.IncludesRedemption(row.Status, includeReversed: false))
            {
                redemptionMetrics.Add(row.Status, row.RedeemedValue, row.RedemptionCount);
                AddProviderAggregate(providers, row);
                AddCategoryAggregate(categories, row);
            }
        }

        decimal redeemedValue = redemptionMetrics.RedeemedValue;
        int redemptionCount = redemptionMetrics.RedemptionCount;
        decimal redeemedFromCancelledCards = await GetRedeemedFromCancelledCardsAsync(range, ct);
        int activeProviders = await db.Providers.AsNoTracking()
            .CountAsync(provider => provider.IsActive, ct);
        IReadOnlyList<BalanceKindTotal> liability =
            await GetBalanceTotalsByKindAndCategoryAsync(now, ct);

        UtcPeriod expiryWindow = new(now, now.AddDays(30));
        int expiringCards = 0;
        var expiringLiability = new LiabilityMetricAccumulator();
        await foreach (ExpiringCardReportRow card in EnumerateExpiringCardsAsync(
            now,
            expiryWindow,
            includeEmpty: false,
            ct).WithCancellation(ct))
        {
            expiringCards++;
            foreach (BalanceKindTotal balance in card.RemainingBalances)
            {
                expiringLiability.Add(
                    balance.Kind,
                    balance.CategoryId,
                    balance.CategoryName,
                    balance.RemainingAmount,
                    UserCardStatus.Active,
                    card.ExpiresAt,
                    now);
            }
        }

        return new AdminDashboardResponse(
            range.From,
            range.To,
            now,
            newUsers,
            pendingSales,
            activatedCardCount,
            SettlementMath.RoundMoney(revenue),
            SettlementMath.RoundMoney(redeemedValue),
            redemptionCount,
            SettlementMath.RoundMoney(redeemedFromCancelledCards),
            activeProviders,
            new DashboardTopList<TopProviderMetric>(
                "RedeemedValue",
                "currency",
                SettlementMath.RoundMoney(redeemedValue),
                providers.Values
                    .OrderByDescending(item => item.RedeemedValue)
                    .ThenByDescending(item => item.RedemptionCount)
                    .ThenBy(item => item.ProviderName, StringComparer.Ordinal)
                    .Take(limit)
                    .Select(item => new TopProviderMetric(
                        item.ProviderId,
                        item.ProviderName,
                        SettlementMath.RoundMoney(item.RedeemedValue),
                        item.RedemptionCount))
                    .ToList()),
            new DashboardTopList<TopCategoryMetric>(
                "RedeemedValue",
                "currency",
                SettlementMath.RoundMoney(redeemedValue),
                categories.Values
                    .OrderByDescending(item => item.RedeemedValue)
                    .ThenByDescending(item => item.RedemptionCount)
                    .ThenBy(item => item.CategoryName, StringComparer.Ordinal)
                    .Take(limit)
                    .Select(item => new TopCategoryMetric(
                        item.CategoryId,
                        item.CategoryName,
                        SettlementMath.RoundMoney(item.RedeemedValue),
                        item.RedemptionCount))
                    .ToList()),
            new DashboardTopList<TopPlanMetric>(
                "ActivatedCardCount",
                "cards",
                activatedCardCount,
                plans.Values
                    .OrderByDescending(item => item.ActivatedCardCount)
                    .ThenByDescending(item => item.Revenue)
                    .ThenBy(item => item.PlanName, StringComparer.Ordinal)
                    .Take(limit)
                    .Select(item => new TopPlanMetric(
                        item.PlanId,
                        item.PlanName,
                        item.ActivatedCardCount,
                        SettlementMath.RoundMoney(item.Revenue)))
                    .ToList()),
            liability,
            expiringCards,
            expiringLiability.ToTotals());
    }

    public async Task<AdminReportPage<SalesReportRow>> GetSalesAsync(
        AdminReportFilters filters,
        CancellationToken ct)
    {
        ReportExecution execution = CreateExecution("sales", filters);
        (int page, int pageSize) = Paging.Normalize(filters.Page, filters.PageSize);
        int skip = (int)Math.Min((long)(page - 1) * pageSize, int.MaxValue);
        var items = new List<SalesReportRow>(pageSize);
        int totalRows = 0;
        int totalCards = 0;
        decimal totalRevenue = 0m;
        await foreach (SalesReportRow row in EnumerateSalesRowsAsync(execution.Range!.Value, ct)
            .WithCancellation(ct))
        {
            if (totalRows >= skip && items.Count < pageSize)
            {
                items.Add(row);
            }

            totalRows++;
            totalCards += row.ActivatedCardCount;
            totalRevenue += row.Revenue;
        }

        return new AdminReportPage<SalesReportRow>(
            Metadata(execution, "ActivatedAt"),
            items,
            page,
            pageSize,
            totalRows,
            [
                new ReportMetricTotal("ActivatedCardCount", "cards", totalCards),
                new ReportMetricTotal("Revenue", "currency", SettlementMath.RoundMoney(totalRevenue))
            ]);
    }

    public async Task<AdminReportPage<RedemptionReportRow>> GetRedemptionsAsync(
        AdminReportFilters filters,
        CancellationToken ct)
    {
        ReportExecution execution = CreateExecution("redemptions", filters);
        (int page, int pageSize) = Paging.Normalize(filters.Page, filters.PageSize);
        int skip = (int)Math.Min((long)(page - 1) * pageSize, int.MaxValue);
        var items = new List<RedemptionReportRow>(pageSize);
        int totalRows = 0;
        int totalRedemptions = 0;
        decimal totalValue = 0m;
        await foreach (RedemptionReportRow row in EnumerateRedemptionRowsAsync(
            execution,
            filters.IncludeReversed,
            filters.ProviderId,
            filters.BranchId,
            filters.CategoryId,
            filters.CashierUserId,
            filters.RedemptionStatus,
            ct).WithCancellation(ct))
        {
            if (totalRows >= skip && items.Count < pageSize)
            {
                items.Add(row);
            }

            totalRows++;
            totalRedemptions += row.RedemptionCount;
            totalValue += row.RedeemedValue;
        }

        return new AdminReportPage<RedemptionReportRow>(
            Metadata(execution, "CreatedAt"),
            items,
            page,
            pageSize,
            totalRows,
            [
                new ReportMetricTotal("RedemptionCount", "redemptions", totalRedemptions),
                new ReportMetricTotal("RedeemedValue", "currency", SettlementMath.RoundMoney(totalValue))
            ]);
    }

    public async Task<AdminReportPage<BalanceReportRow>> GetBalancesAsync(
        AdminReportFilters filters,
        CancellationToken ct)
    {
        if (filters.MinAmount is < 0m)
        {
            throw new AppException(
                StatusCodes.Status400BadRequest,
                "Invalid minimum amount",
                "minAmount cannot be negative.");
        }

        ReportExecution execution = CreateExecution("balances", filters);
        DateTimeOffset now = execution.AsOf;
        (int page, int pageSize) = Paging.Normalize(filters.Page, filters.PageSize);
        int skip = (int)Math.Min((long)(page - 1) * pageSize, int.MaxValue);
        var items = new List<BalanceReportRow>(pageSize);
        var totals = new Dictionary<CardPlanEntitlementKind, decimal>();
        int totalRows = 0;
        await foreach (BalanceReportRow row in EnumerateBalanceRowsAsync(
            filters,
            execution.Range,
            now,
            ct).WithCancellation(ct))
        {
            if (totalRows >= skip && items.Count < pageSize)
            {
                items.Add(row);
            }

            totalRows++;
            totals[row.Kind] = totals.GetValueOrDefault(row.Kind) + row.RemainingAmount;
        }

        return new AdminReportPage<BalanceReportRow>(
            Metadata(execution, "ActivatedAt"),
            items,
            page,
            pageSize,
            totalRows,
            Enum.GetValues<CardPlanEntitlementKind>()
                .Select(kind => new ReportMetricTotal(
                    kind.ToString(),
                    UnitFor(kind),
                    totals.GetValueOrDefault(kind)))
                .ToList());
    }

    public async Task<AdminReportPage<ExpiringCardReportRow>> GetExpiringCardsAsync(
        AdminReportFilters filters,
        CancellationToken ct)
    {
        ReportExecution execution = CreateExecution("expiring-cards", filters);
        (int page, int pageSize) = Paging.Normalize(filters.Page, filters.PageSize);
        int skip = (int)Math.Min((long)(page - 1) * pageSize, int.MaxValue);
        var items = new List<ExpiringCardReportRow>(pageSize);
        int totalRows = 0;
        await foreach (ExpiringCardReportRow row in EnumerateExpiringCardsAsync(
            execution.AsOf,
            execution.ExpiryPeriod!.Value,
            filters.IncludeEmpty,
            ct).WithCancellation(ct))
        {
            if (totalRows >= skip && items.Count < pageSize)
            {
                items.Add(row);
            }

            totalRows++;
        }

        return new AdminReportPage<ExpiringCardReportRow>(
            Metadata(execution, "ExpiresAt"),
            items,
            page,
            pageSize,
            totalRows,
            [new ReportMetricTotal("ExpiringCards", "cards", totalRows)]);
    }

    public async Task<AdminReportPage<SettlementSummaryReportRow>> GetSettlementSummaryAsync(
        AdminReportFilters filters,
        CancellationToken ct)
    {
        ReportExecution execution = CreateExecution("settlements-summary", filters);
        List<SettlementSummaryReportRow> rows = await GetSettlementSummaryRowsAsync(
            execution.Range!.Value,
            filters.ProviderId,
            filters.Status,
            ct);
        (int page, int pageSize) = Paging.Normalize(filters.Page, filters.PageSize);
        List<SettlementSummaryReportRow> ordered = rows
            .OrderBy(row => row.ProviderName)
            .ThenBy(row => row.Status)
            .ToList();
        int totalRows = ordered.Count;
        List<SettlementSummaryReportRow> items = ordered
            .Skip((int)Math.Min((long)(page - 1) * pageSize, int.MaxValue))
            .Take(pageSize)
            .ToList();
        return new AdminReportPage<SettlementSummaryReportRow>(
            Metadata(execution, "SettlementPeriod"),
            items,
            page,
            pageSize,
            totalRows,
            [
                new ReportMetricTotal(
                    "GrossAmount",
                    "currency",
                    SettlementMath.RoundMoney(ordered.Sum(row => row.GrossAmount))),
                new ReportMetricTotal(
                    "CommissionAmount",
                    "currency",
                    SettlementMath.RoundMoney(ordered.Sum(row => row.CommissionAmount))),
                new ReportMetricTotal(
                    "NetAmount",
                    "currency",
                    SettlementMath.RoundMoney(ordered.Sum(row => row.NetAmount))),
                new ReportMetricTotal(
                    "UnpaidAmountOwed",
                    "currency",
                    SettlementMath.RoundMoney(ordered.Sum(row => row.UnpaidAmountOwed)))
            ]);
    }

    public async Task<CsvExportFile> PrepareCsvExportAsync(
        string reportName,
        AdminReportFilters filters,
        Guid adminUserId,
        CancellationToken ct)
    {
        AdminReportFilters exportFilters = filters with { Page = 1, PageSize = 1 };
        CsvExportPlan plan = reportName switch
        {
            "sales" => await PreparePlanAsync(
                reportName,
                exportFilters,
                adminUserId,
                "RowType,Day,PlanGroupId,PlanGroupName,PlanId,PlanName,CategoryId,CategoryName,ActivatedCardCount,Revenue",
                GetSalesAsync,
                GetSalesCsvRowsAsync,
                (row, _) => CsvRow(
                    "DATA",
                    row.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    row.PlanGroupId.ToString("D"),
                    row.PlanGroupName,
                    row.PlanId.ToString("D"),
                    row.PlanName,
                    row.CategoryId?.ToString("D"),
                    row.CategoryName,
                    NumberCell(row.ActivatedCardCount.ToString(CultureInfo.InvariantCulture)),
                    NumberCell(Money(row.Revenue))),
                page => [
                    CsvRow("TOTAL", "", "", "", "", "", "", "", MetricValue(page, "ActivatedCardCount"), MetricValue(page, "Revenue"))
                ],
                ct),
            "redemptions" => await PreparePlanAsync(
                reportName,
                exportFilters,
                adminUserId,
                "RowType,Day,ProviderId,ProviderName,BranchId,BranchName,CategoryId,CategoryName,CashierUserId,Status,RedemptionCount,RedeemedValue",
                GetRedemptionsAsync,
                (metadata, token) => GetRedemptionsCsvRowsAsync(filters, metadata, token),
                (row, _) => CsvRow(
                    "DATA",
                    row.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    row.ProviderId.ToString("D"),
                    row.ProviderName,
                    row.BranchId.ToString("D"),
                    row.BranchName,
                    row.CategoryId.ToString("D"),
                    row.CategoryName,
                    row.CashierUserId.ToString("D"),
                    row.Status.ToString(),
                    NumberCell(row.RedemptionCount.ToString(CultureInfo.InvariantCulture)),
                    NumberCell(Money(row.RedeemedValue))),
                page => [
                    CsvRow("TOTAL", "", "", "", "", "", "", "", "", "", MetricValue(page, "RedemptionCount"), MetricValue(page, "RedeemedValue"))
                ],
                ct),
            "balances" => await PreparePlanAsync(
                reportName,
                exportFilters,
                adminUserId,
                "RowType,UserId,UserDisplayName,UserEmail,CardId,PlanName,BalanceId,Kind,CategoryId,CategoryName,RemainingAmount,ExpiresAtUtc",
                GetBalancesAsync,
                (metadata, token) => GetBalancesCsvRowsAsync(filters, metadata, token),
                (row, _) => CsvRow(
                    "DATA",
                    row.UserId.ToString("D"),
                    row.UserDisplayName,
                    row.UserEmail,
                    row.CardId.ToString("D"),
                    row.PlanName,
                    row.BalanceId.ToString("D"),
                    row.Kind.ToString(),
                    row.CategoryId?.ToString("D"),
                    row.CategoryName,
                    NumberCell(Money(row.RemainingAmount)),
                    UtcTimestamp(row.ExpiresAt)),
                page => Enum.GetValues<CardPlanEntitlementKind>()
                    .Select(kind => CsvRow(
                        "TOTAL",
                        "",
                        "",
                        "",
                        "",
                        "",
                        "",
                        kind.ToString(),
                        "",
                        "",
                        MetricValue(page, kind.ToString()),
                        ""))
                    .ToArray(),
                ct),
            "expiring-cards" => await PreparePlanAsync(
                reportName,
                exportFilters,
                adminUserId,
                "RowType,CardId,UserId,UserDisplayName,UserEmail,PlanName,ExpiresAtUtc,DaysUntilExpiry,GoodsCredit,ServiceCredit,ServiceUnits",
                GetExpiringCardsAsync,
                (metadata, token) => GetExpiringCardsCsvRowsAsync(filters, metadata, token),
                (row, _) => CsvRow(
                    "DATA",
                    row.CardId.ToString("D"),
                    row.UserId.ToString("D"),
                    row.UserDisplayName,
                    row.UserEmail,
                    row.PlanName,
                    UtcTimestamp(row.ExpiresAt),
                    NumberCell(row.DaysUntilExpiry.ToString(CultureInfo.InvariantCulture)),
                    NumberCell(Money(SumBalanceKind(row, CardPlanEntitlementKind.GoodsCredit))),
                    NumberCell(Money(SumBalanceKind(row, CardPlanEntitlementKind.ServiceCredit))),
                    NumberCell(Money(SumBalanceKind(row, CardPlanEntitlementKind.ServiceUnits)))),
                page => [
                    CsvRow("TOTAL", "", "", "", "", "", "", MetricValue(page, "ExpiringCards"), "", "", "")
                ],
                ct),
            "settlements-summary" => await PreparePlanAsync(
                reportName,
                exportFilters,
                adminUserId,
                "RowType,ProviderId,ProviderName,Status,SettlementCount,GrossAmount,CommissionAmount,NetAmount,UnpaidAmountOwed",
                GetSettlementSummaryAsync,
                (metadata, token) => GetSettlementSummaryCsvRowsAsync(filters, metadata, token),
                (row, _) => CsvRow(
                    "DATA",
                    row.ProviderId.ToString("D"),
                    row.ProviderName,
                    row.Status.ToString(),
                    NumberCell(row.SettlementCount.ToString(CultureInfo.InvariantCulture)),
                    NumberCell(Money(row.GrossAmount)),
                    NumberCell(Money(row.CommissionAmount)),
                    NumberCell(Money(row.NetAmount)),
                    NumberCell(Money(row.UnpaidAmountOwed))),
                page => [
                    CsvRow(
                        "TOTAL",
                        "",
                        "",
                        "",
                        "",
                        MetricValue(page, "GrossAmount"),
                        MetricValue(page, "CommissionAmount"),
                        MetricValue(page, "NetAmount"),
                        MetricValue(page, "UnpaidAmountOwed"))
                ],
                ct),
            _ => throw new AppException(
                StatusCodes.Status400BadRequest,
                "Unknown report",
                "The requested report export is not supported.")
        };

        return new CsvExportFile(
            $"admin-{reportName}.csv",
            (stream, writeCt) => WriteCsvAsync(stream, plan, writeCt));
    }

    private async Task<CsvExportPlan> PreparePlanAsync<T>(
        string reportName,
        AdminReportFilters filters,
        Guid adminUserId,
        string header,
        Func<AdminReportFilters, CancellationToken, Task<AdminReportPage<T>>> report,
        Func<ReportMetadata, CancellationToken, IAsyncEnumerable<T>> rows,
        Func<T, AdminReportPage<T>, string> formatRow,
        Func<AdminReportPage<T>, IReadOnlyList<string>> footer,
        CancellationToken ct)
    {
        AdminReportPage<T> summary = await report(filters, ct);
        if (summary.TotalCount > settings.Value.CsvMaxRows)
        {
            throw new AppException(
                StatusCodes.Status400BadRequest,
                "CSV export row limit exceeded",
                $"The filtered report contains more than {settings.Value.CsvMaxRows} rows. Narrow the date range or filters.");
        }

        await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
        {
            db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                adminUserId,
                "ReportExported",
                reportName,
                Guid.Empty,
                new
                {
                    ReportName = reportName,
                    filters.From,
                    filters.To,
                    filters.ProviderId,
                    filters.BranchId,
                    filters.CategoryId,
                    filters.CashierUserId,
                    filters.UserId,
                    filters.Kind,
                    filters.Status,
                    filters.RedemptionStatus,
                    filters.MinAmount,
                    filters.IncludeReversed,
                    filters.IncludeExpired,
                    filters.IncludeEmpty,
                    filters.Days,
                    RowCount = summary.TotalCount
                }));
            await db.SaveChangesAsync(ct);
        }, ct);

        return new CsvExportPlan(
            header,
            summary.TotalCount,
            async (writer, writeCt) =>
            {
                await foreach (T row in rows(summary.Metadata, writeCt).ConfigureAwait(false))
                {
                    await writer.WriteLineAsync(formatRow(row, summary).AsMemory(), writeCt);
                }

                foreach (string line in footer(summary))
                {
                    await writer.WriteLineAsync(line.AsMemory(), writeCt);
                }
            });
    }

    private static async Task WriteCsvAsync(
        Stream stream,
        CsvExportPlan plan,
        CancellationToken ct)
    {
        await stream.WriteAsync(Utf8Bom, ct);
        await using var writer = new StreamWriter(
            stream,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            bufferSize: 4096,
            leaveOpen: true);
        await writer.WriteLineAsync(plan.Header.AsMemory(), ct);
        await plan.WriteRowsAsync(writer, ct);
        await writer.FlushAsync(ct);
    }

    private async Task<int> CountUsersInRangeAsync(ReportDateRange range, CancellationToken ct)
    {
        IQueryable<AppUser> query = db.Users.AsNoTracking();
        if (!IsSqlite)
        {
            return await query.CountAsync(user =>
                user.CreatedAt >= range.UtcPeriod.Start &&
                user.CreatedAt < range.UtcPeriod.End,
                ct);
        }

        int count = 0;
        await foreach (AppUser user in query.AsAsyncEnumerable().WithCancellation(ct))
        {
            if (Contains(range.UtcPeriod, user.CreatedAt))
            {
                count++;
            }
        }

        return count;
    }

    private IAsyncEnumerable<SalesReportRow> GetSalesCsvRowsAsync(
        ReportMetadata metadata,
        CancellationToken ct)
        => EnumerateSalesRowsAsync(ResolveMetadataRange(metadata), ct);

    private IAsyncEnumerable<RedemptionReportRow> GetRedemptionsCsvRowsAsync(
        AdminReportFilters filters,
        ReportMetadata metadata,
        CancellationToken ct)
    {
        ReportDateRange range = ResolveMetadataRange(metadata);
        var execution = new ReportExecution(
            range,
            metadata.AsOf ?? timeProvider.GetUtcNow(),
            null,
            range.From,
            range.To);
        return EnumerateRedemptionRowsAsync(
            execution,
            filters.IncludeReversed,
            filters.ProviderId,
            filters.BranchId,
            filters.CategoryId,
            filters.CashierUserId,
            filters.RedemptionStatus,
            ct);
    }

    private IAsyncEnumerable<BalanceReportRow> GetBalancesCsvRowsAsync(
        AdminReportFilters filters,
        ReportMetadata metadata,
        CancellationToken ct)
        => EnumerateBalanceRowsAsync(
            filters,
            ReportDateRange.ResolveOptional(metadata.From, metadata.To, timeProvider),
            metadata.AsOf ?? timeProvider.GetUtcNow(),
            ct);

    private IAsyncEnumerable<ExpiringCardReportRow> GetExpiringCardsCsvRowsAsync(
        AdminReportFilters filters,
        ReportMetadata metadata,
        CancellationToken ct)
    {
        DateTimeOffset asOf = metadata.AsOf ?? timeProvider.GetUtcNow();
        UtcPeriod window = filters.From is not null || filters.To is not null
            ? ResolveMetadataRange(metadata).UtcPeriod
            : new UtcPeriod(asOf, asOf.AddDays(filters.Days ?? 30));
        return EnumerateExpiringCardsAsync(asOf, window, filters.IncludeEmpty, ct);
    }

    private IAsyncEnumerable<SettlementSummaryReportRow> GetSettlementSummaryCsvRowsAsync(
        AdminReportFilters filters,
        ReportMetadata metadata,
        CancellationToken ct)
        => EnumerateSettlementSummaryRowsAsync(
            ResolveMetadataRange(metadata),
            filters.ProviderId,
            filters.Status,
            ct);

    private async IAsyncEnumerable<SettlementSummaryReportRow> EnumerateSettlementSummaryRowsAsync(
        ReportDateRange range,
        Guid? providerId,
        SettlementStatus? status,
        [EnumeratorCancellation] CancellationToken ct)
    {
        if (IsSqlite)
        {
            foreach (SettlementSummaryReportRow row in await GetSettlementSummaryRowsAsync(
                range,
                providerId,
                status,
                ct))
            {
                yield return row;
            }

            yield break;
        }

        await foreach (SettlementSummaryReportRow row in SettlementSummaryQuery(range, providerId, status)
            .OrderBy(item => item.ProviderName)
            .ThenBy(item => item.Status)
            .AsAsyncEnumerable()
            .WithCancellation(ct))
        {
            yield return row;
        }
    }

    private async Task<List<SettlementSummaryReportRow>> GetSettlementSummaryRowsAsync(
        ReportDateRange range,
        Guid? providerId,
        SettlementStatus? status,
        CancellationToken ct)
    {
        if (!IsSqlite)
        {
            return await SettlementSummaryQuery(range, providerId, status)
                .OrderBy(row => row.ProviderName)
                .ThenBy(row => row.Status)
                .ToListAsync(ct);
        }

        IQueryable<Settlement> query = db.Settlements.AsNoTracking()
            .Where(settlement =>
                !settlement.IsDeleted &&
                settlement.PeriodStart <= range.To &&
                settlement.PeriodEnd >= range.From);
        if (providerId is { } selectedProvider)
        {
            query = query.Where(settlement => settlement.ProviderId == selectedProvider);
        }

        if (status is { } selectedStatus)
        {
            query = query.Where(settlement => settlement.Status == selectedStatus);
        }

        List<SettlementSummaryEvent> events = await (
            from settlement in query
            join provider in db.Providers.AsNoTracking()
                on settlement.ProviderId equals provider.Id
            select new SettlementSummaryEvent(
                settlement.ProviderId,
                provider.Name,
                settlement.Status,
                settlement.GrossAmount,
                settlement.CommissionAmount,
                settlement.NetAmount))
            .ToListAsync(ct);

        return events
            .GroupBy(item => (item.ProviderId, item.ProviderName, item.Status))
            .Select(group => new SettlementSummaryReportRow(
                group.Key.ProviderId,
                group.Key.ProviderName,
                group.Key.Status,
                group.Count(),
                group.Sum(item => item.GrossAmount),
                group.Sum(item => item.CommissionAmount),
                group.Sum(item => item.NetAmount),
                group.Key.Status == SettlementStatus.Paid
                    ? 0m
                    : group.Sum(item => item.NetAmount)))
            .ToList();
    }

    private ReportDateRange ResolveMetadataRange(ReportMetadata metadata)
    {
        if (metadata.From is not { } from || metadata.To is not { } to)
        {
            throw new InvalidOperationException("The report date range was not resolved.");
        }

        return ReportDateRange.Resolve(from, to, timeProvider);
    }

    private async Task<PendingSalesMetric> GetPendingSalesAsync(
        ReportDateRange range,
        CancellationToken ct)
    {
        IQueryable<PendingCardEvent> query = db.UserCards.AsNoTracking()
            .Where(card => card.Status == UserCardStatus.PendingPayment)
            .Select(card => new PendingCardEvent(card.PurchasedAt, card.PricePaid));
        if (!IsSqlite)
        {
            query = query.Where(card =>
                card.PurchasedAt >= range.UtcPeriod.Start &&
                card.PurchasedAt < range.UtcPeriod.End);
        }

        int count = 0;
        decimal amount = 0m;
        await foreach (PendingCardEvent card in query.AsAsyncEnumerable().WithCancellation(ct))
        {
            if (Contains(range.UtcPeriod, card.PurchasedAt))
            {
                count++;
                amount += card.PricePaid;
            }
        }

        return new PendingSalesMetric(count, SettlementMath.RoundMoney(amount));
    }

    private async Task<decimal> GetRedeemedFromCancelledCardsAsync(
        ReportDateRange range,
        CancellationToken ct)
    {
        IQueryable<Redemption> query = db.Redemptions.AsNoTracking()
            .Include(redemption => redemption.Lines)
                .ThenInclude(line => line.Allocations)
                    .ThenInclude(allocation => allocation.UserCardBalance)
                        .ThenInclude(balance => balance.UserCard)
            .AsSplitQuery()
            .Where(redemption => redemption.Status == RedemptionStatus.Completed);
        if (!IsSqlite)
        {
            query = query.Where(redemption =>
                redemption.CreatedAt >= range.UtcPeriod.Start &&
                redemption.CreatedAt < range.UtcPeriod.End);
        }

        decimal total = 0m;
        await foreach (Redemption redemption in query.AsAsyncEnumerable().WithCancellation(ct))
        {
            if (Contains(range.UtcPeriod, redemption.CreatedAt) &&
                redemption.Lines
                    .SelectMany(line => line.Allocations)
                    .Any(allocation =>
                        allocation.UserCardBalance.UserCard.Status == UserCardStatus.Cancelled))
            {
                total += redemption.TotalAmount;
            }
        }

        return SettlementMath.RoundMoney(total);
    }

    private async Task<IReadOnlyList<BalanceKindTotal>> GetBalanceTotalsByKindAndCategoryAsync(
        DateTimeOffset now,
        CancellationToken ct)
    {
        var totals = new LiabilityMetricAccumulator();
        await foreach (BalanceReportRow row in EnumerateBalanceRowsAsync(
            new AdminReportFilters(null, null, 1, 1),
            null,
            now,
            ct).WithCancellation(ct))
        {
            totals.Add(
                row.Kind,
                row.CategoryId,
                row.CategoryName,
                row.RemainingAmount,
                UserCardStatus.Active,
                row.ExpiresAt,
                now);
        }

        return totals.ToTotals();
    }

    private async IAsyncEnumerable<SalesReportRow> EnumerateSalesRowsAsync(
        ReportDateRange range,
        [EnumeratorCancellation] CancellationToken ct)
    {
        IQueryable<SaleEvent> baseQuery =
            from card in db.UserCards.AsNoTracking()
            join category in db.Categories.AsNoTracking()
                on card.CategoryId equals (Guid?)category.Id into categoryRows
            from category in categoryRows.DefaultIfEmpty()
            where card.ActivatedAt != null &&
                (card.Status == UserCardStatus.Active || card.Status == UserCardStatus.Expired)
            select new SaleEvent(
                card.ActivatedAt!.Value,
                card.Status,
                card.CardPlanGroupId,
                card.GroupName,
                card.CardPlanId,
                card.PlanName,
                card.CategoryId,
                category == null ? "All categories" : category.Name,
                card.PricePaid);

        for (DateOnly day = range.From; day <= range.To; day = day.AddDays(1))
        {
            UtcPeriod dayPeriod = CairoPeriodResolver.GetCalendarDays(day, 1);
            IQueryable<SaleEvent> query = baseQuery;
            if (!IsSqlite)
            {
                query = query.Where(item =>
                    item.ActivatedAt >= dayPeriod.Start &&
                    item.ActivatedAt < dayPeriod.End);
            }

            var aggregates = new Dictionary<SalesGroupKey, (int Count, decimal Revenue)>();
            await foreach (SaleEvent item in query.AsAsyncEnumerable().WithCancellation(ct))
            {
                if (!AdminDashboardMetricCalculator.IncludesRevenueCard(item.Status) ||
                    !Contains(dayPeriod, item.ActivatedAt) ||
                    CairoPeriodResolver.CairoDate(item.ActivatedAt) != day)
                {
                    continue;
                }

                var key = new SalesGroupKey(
                    item.PlanGroupId,
                    item.PlanGroupName,
                    item.PlanId,
                    item.PlanName,
                    item.CategoryId,
                    item.CategoryName);
                (int count, decimal amount) = aggregates.GetValueOrDefault(key);
                aggregates[key] = (count + 1, amount + item.PricePaid);
            }

            foreach (KeyValuePair<SalesGroupKey, (int Count, decimal Revenue)> pair in aggregates
                .OrderBy(item => item.Key.PlanGroupName, StringComparer.Ordinal)
                .ThenBy(item => item.Key.PlanName, StringComparer.Ordinal)
                .ThenBy(item => item.Key.CategoryName, StringComparer.Ordinal))
            {
                yield return new SalesReportRow(
                    day,
                    pair.Key.PlanGroupId,
                    pair.Key.PlanGroupName,
                    pair.Key.PlanId,
                    pair.Key.PlanName,
                    pair.Key.CategoryId,
                    pair.Key.CategoryName,
                    pair.Value.Count,
                    SettlementMath.RoundMoney(pair.Value.Revenue));
            }
        }
    }

    private async IAsyncEnumerable<RedemptionReportRow> EnumerateRedemptionRowsAsync(
        ReportExecution execution,
        bool includeReversed,
        Guid? providerId,
        Guid? branchId,
        Guid? categoryId,
        Guid? cashierUserId,
        RedemptionStatus? status,
        [EnumeratorCancellation] CancellationToken ct)
    {
        ReportDateRange range = execution.Range!.Value;
        IQueryable<Redemption> redemptionQuery = db.Redemptions.AsNoTracking()
            .Where(redemption => redemption.Status == RedemptionStatus.Completed ||
                (includeReversed && redemption.Status == RedemptionStatus.Reversed));
        if (providerId is { } selectedProvider)
        {
            redemptionQuery = redemptionQuery.Where(redemption => redemption.ProviderId == selectedProvider);
        }

        if (branchId is { } selectedBranch)
        {
            redemptionQuery = redemptionQuery.Where(redemption => redemption.BranchId == selectedBranch);
        }

        if (cashierUserId is { } selectedCashier)
        {
            redemptionQuery = redemptionQuery.Where(redemption => redemption.CashierUserId == selectedCashier);
        }

        if (status is { } selectedStatus)
        {
            redemptionQuery = redemptionQuery.Where(redemption => redemption.Status == selectedStatus);
        }

        IQueryable<RedemptionEvent> baseQuery =
            from redemption in redemptionQuery
            join provider in db.Providers.AsNoTracking() on redemption.ProviderId equals provider.Id
            join branch in db.Branches.AsNoTracking() on redemption.BranchId equals branch.Id
            join category in db.Categories.AsNoTracking() on provider.CategoryId equals category.Id
            where categoryId == null || provider.CategoryId == categoryId
            select new RedemptionEvent(
                redemption.CreatedAt,
                redemption.ProviderId,
                provider.Name,
                redemption.BranchId,
                branch.Name,
                provider.CategoryId,
                category.Name,
                redemption.CashierUserId,
                redemption.Status,
                redemption.TotalAmount);

        for (DateOnly day = range.From; day <= range.To; day = day.AddDays(1))
        {
            UtcPeriod dayPeriod = CairoPeriodResolver.GetCalendarDays(day, 1);
            IQueryable<RedemptionEvent> query = baseQuery;
            if (!IsSqlite)
            {
                query = query.Where(item =>
                    item.CreatedAt >= dayPeriod.Start &&
                    item.CreatedAt < dayPeriod.End);
            }

            var aggregates = new Dictionary<RedemptionGroupKey, (int Count, decimal Value)>();
            await foreach (RedemptionEvent item in query.AsAsyncEnumerable().WithCancellation(ct))
            {
                if (!AdminDashboardMetricCalculator.IncludesRedemption(item.Status, includeReversed) ||
                    !Contains(dayPeriod, item.CreatedAt) ||
                    CairoPeriodResolver.CairoDate(item.CreatedAt) != day)
                {
                    continue;
                }

                var key = new RedemptionGroupKey(
                    item.ProviderId,
                    item.ProviderName,
                    item.BranchId,
                    item.BranchName,
                    item.CategoryId,
                    item.CategoryName,
                    item.CashierUserId,
                    item.Status);
                (int count, decimal amount) = aggregates.GetValueOrDefault(key);
                aggregates[key] = (count + 1, amount + item.TotalAmount);
            }

            foreach (KeyValuePair<RedemptionGroupKey, (int Count, decimal Value)> pair in aggregates
                .OrderBy(item => item.Key.ProviderName, StringComparer.Ordinal)
                .ThenBy(item => item.Key.BranchName, StringComparer.Ordinal)
                .ThenBy(item => item.Key.CategoryName, StringComparer.Ordinal)
                .ThenBy(item => item.Key.CashierUserId)
                .ThenBy(item => item.Key.Status))
            {
                yield return new RedemptionReportRow(
                    day,
                    pair.Key.ProviderId,
                    pair.Key.ProviderName,
                    pair.Key.BranchId,
                    pair.Key.BranchName,
                    pair.Key.CategoryId,
                    pair.Key.CategoryName,
                    pair.Key.CashierUserId,
                    pair.Key.Status,
                    pair.Value.Count,
                    SettlementMath.RoundMoney(pair.Value.Value));
            }
        }
    }

    private async IAsyncEnumerable<BalanceReportRow> EnumerateBalanceRowsAsync(
        AdminReportFilters filters,
        ReportDateRange? range,
        DateTimeOffset now,
        [EnumeratorCancellation] CancellationToken ct)
    {
        IQueryable<BalanceEvent> query =
            from balance in db.UserCardBalances.AsNoTracking()
            join card in db.UserCards.AsNoTracking() on balance.UserCardId equals card.Id
            join user in db.Users.AsNoTracking() on card.UserId equals user.Id
            join category in db.Categories.AsNoTracking()
                on balance.CategoryId equals (Guid?)category.Id into categories
            from category in categories.DefaultIfEmpty()
            where balance.RemainingAmount > 0m &&
                (filters.IncludeExpired
                    ? card.Status == UserCardStatus.Active || card.Status == UserCardStatus.Expired
                    : card.Status == UserCardStatus.Active)
            orderby user.Id, card.Id, balance.Id
            select new BalanceEvent(
                user.Id,
                user.DisplayName ?? string.Empty,
                user.Email ?? string.Empty,
                card.Id,
                card.PlanName,
                balance.Id,
                balance.Kind,
                balance.CategoryId,
                category == null ? "All categories" : category.Name,
                balance.RemainingAmount,
                card.ExpiresAt,
                card.ActivatedAt,
                card.Status);

        if (filters.Kind is { } kind)
        {
            query = query.Where(item => item.Kind == kind);
        }

        if (filters.CategoryId is { } categoryId)
        {
            query = query.Where(item => item.CategoryId == categoryId);
        }

        if (filters.MinAmount is { } minAmount)
        {
            query = query.Where(item => item.RemainingAmount >= minAmount);
        }

        if (range is { } queryRange && !IsSqlite)
        {
            query = query.Where(item =>
                item.ActivatedAt != null &&
                item.ActivatedAt >= queryRange.UtcPeriod.Start &&
                item.ActivatedAt < queryRange.UtcPeriod.End);
        }

        await foreach (BalanceEvent item in query.AsAsyncEnumerable().WithCancellation(ct))
        {
            if (!AdminDashboardMetricCalculator.IncludesLiability(
                item.CardStatus,
                item.ExpiresAt,
                now,
                filters.IncludeExpired))
            {
                continue;
            }

            if (range is { } activeRange &&
                (item.ActivatedAt is not { } activatedAt ||
                 !Contains(activeRange.UtcPeriod, activatedAt)))
            {
                continue;
            }

            yield return new BalanceReportRow(
                item.UserId,
                item.UserDisplayName,
                item.UserEmail,
                item.CardId,
                item.PlanName,
                item.BalanceId,
                item.Kind,
                item.CategoryId,
                item.CategoryName,
                item.RemainingAmount,
                item.ExpiresAt);
        }
    }

    private async IAsyncEnumerable<ExpiringCardReportRow> EnumerateExpiringCardsAsync(
        DateTimeOffset now,
        UtcPeriod window,
        bool includeEmpty,
        [EnumeratorCancellation] CancellationToken ct)
    {
        IQueryable<UserCard> query = db.UserCards.AsNoTracking()
            .Include(card => card.User)
            .Include(card => card.Balances)
            .Where(card =>
                card.Status == UserCardStatus.Active &&
                card.ExpiresAt != null);

        bool sqlite = IsSqlite;
        if (!sqlite)
        {
            query = query.Where(card =>
                card.ExpiresAt > now &&
                card.ExpiresAt >= window.Start &&
                card.ExpiresAt < window.End);
            if (!includeEmpty)
            {
                query = query.Where(card =>
                    card.Balances.Any(balance => balance.RemainingAmount > 0m));
            }

            query = query.OrderBy(card => card.ExpiresAt).ThenBy(card => card.Id);
        }

        Dictionary<Guid, string> categories = await db.Categories.AsNoTracking()
            .ToDictionaryAsync(category => category.Id, category => category.Name, ct);

        List<ExpiringCardReportRow>? sqliteRows = sqlite ? [] : null;
        await foreach (UserCard card in query.AsAsyncEnumerable().WithCancellation(ct))
        {
            if (card.ExpiresAt is not { } expiresAt ||
                expiresAt <= now ||
                !Contains(window, expiresAt))
            {
                continue;
            }

            IGrouping<(CardPlanEntitlementKind Kind, Guid? CategoryId), UserCardBalance>[] groupedBalances =
                card.Balances
                    .Where(balance => balance.RemainingAmount > 0m)
                    .GroupBy(balance => (balance.Kind, balance.CategoryId))
                    .ToArray();
            if (!includeEmpty && groupedBalances.Length == 0)
            {
                continue;
            }

            List<BalanceKindTotal> remaining = groupedBalances
                .Select(group => new BalanceKindTotal(
                    group.Key.Kind,
                    group.Key.CategoryId,
                    group.Key.CategoryId is { } categoryId
                        ? categories.GetValueOrDefault(categoryId, categoryId.ToString("D"))
                        : "All categories",
                    UnitFor(group.Key.Kind),
                    group.Sum(balance => balance.RemainingAmount)))
                .OrderBy(balance => balance.Kind)
                .ThenBy(balance => balance.CategoryName, StringComparer.Ordinal)
                .ToList();
            var row = new ExpiringCardReportRow(
                card.Id,
                card.UserId,
                card.User.DisplayName ?? string.Empty,
                card.User.Email ?? string.Empty,
                card.PlanName,
                expiresAt,
                CairoPeriodResolver.CairoDate(expiresAt).DayNumber -
                    CairoPeriodResolver.CairoDate(now).DayNumber,
                remaining);
            if (sqliteRows is not null)
            {
                sqliteRows.Add(row);
            }
            else
            {
                yield return row;
            }
        }

        foreach (ExpiringCardReportRow row in (sqliteRows ?? [])
            .OrderBy(item => item.ExpiresAt)
            .ThenBy(item => item.CardId))
        {
            yield return row;
        }
    }

    private IQueryable<SettlementSummaryReportRow> SettlementSummaryQuery(
        ReportDateRange range,
        Guid? providerId,
        SettlementStatus? status)
    {
        IQueryable<Settlement> settlements = db.Settlements.AsNoTracking()
            .Where(settlement =>
                !settlement.IsDeleted &&
                settlement.PeriodStart <= range.To &&
                settlement.PeriodEnd >= range.From);
        if (providerId is { } selectedProvider)
        {
            settlements = settlements.Where(settlement => settlement.ProviderId == selectedProvider);
        }

        if (status is { } selectedStatus)
        {
            settlements = settlements.Where(settlement => settlement.Status == selectedStatus);
        }

        return from settlement in settlements
               join provider in db.Providers.AsNoTracking()
                   on settlement.ProviderId equals provider.Id
               group settlement by new
               {
                   settlement.ProviderId,
                   provider.Name,
                   settlement.Status
               }
            into grouped
               select new SettlementSummaryReportRow(
                   grouped.Key.ProviderId,
                   grouped.Key.Name,
                   grouped.Key.Status,
                   grouped.Count(),
                   grouped.Sum(item => item.GrossAmount),
                   grouped.Sum(item => item.CommissionAmount),
                   grouped.Sum(item => item.NetAmount),
                   grouped.Key.Status != SettlementStatus.Paid
                       ? grouped.Sum(item => item.NetAmount)
                       : 0m);
    }

    private ReportExecution CreateExecution(string reportName, AdminReportFilters filters)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (reportName == "balances")
        {
            ReportDateRange? optionalRange =
                ReportDateRange.ResolveOptional(filters.From, filters.To, timeProvider);
            return new ReportExecution(optionalRange, now, null, optionalRange?.From, optionalRange?.To);
        }

        if (reportName == "expiring-cards")
        {
            ReportDateRange? customRange =
                ReportDateRange.ResolveOptional(filters.From, filters.To, timeProvider);
            if (customRange is { } selectedRange)
            {
                return new ReportExecution(
                    selectedRange,
                    now,
                    selectedRange.UtcPeriod,
                    selectedRange.From,
                    selectedRange.To);
            }

            int days = filters.Days ?? 30;
            if (days is < 1 or > 365)
            {
                throw new AppException(
                    StatusCodes.Status400BadRequest,
                    "Invalid days",
                    "days must be between 1 and 365.");
            }

            UtcPeriod window = new(now, now.AddDays(days));
            return new ReportExecution(
                null,
                now,
                window,
                CairoPeriodResolver.CairoDate(now),
                CairoPeriodResolver.CairoDate(window.End.AddTicks(-1)));
        }

        ReportDateRange range = ReportDateRange.Resolve(filters.From, filters.To, timeProvider);
        return new ReportExecution(range, now, null, range.From, range.To);
    }

    private static ReportMetadata Metadata(ReportExecution execution, string dateFilter)
        => new(execution.EffectiveFrom, execution.EffectiveTo, execution.AsOf, dateFilter);

    private static bool Contains(UtcPeriod period, DateTimeOffset instant)
        => instant >= period.Start && instant < period.End;

    private static string UnitFor(CardPlanEntitlementKind kind)
        => kind == CardPlanEntitlementKind.ServiceUnits ? "units" : "currency";

    private bool IsSqlite
        => string.Equals(
            db.Database.ProviderName,
            "Microsoft.EntityFrameworkCore.Sqlite",
            StringComparison.Ordinal);

    private static string Money(decimal amount)
        => amount.ToString("0.00", CultureInfo.InvariantCulture);

    private static string UtcTimestamp(DateTimeOffset? value)
        => value?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) ?? string.Empty;

    private static CsvCell NumberCell(string value) => new(value, true);

    private static string CsvRow(params CsvCell[] values)
        => string.Join(',', values.Select(cell => cell.Value is null
            ? "\"\""
            : cell.IsNumeric
                ? cell.Value
                : QuoteCsvText(cell.Value)));

    private static string QuoteCsvText(string value)
    {
        string safeValue = CsvTextSafety.ProtectFormulaInjection(value);
        return $"\"{safeValue.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    private static CsvCell MetricValue<T>(AdminReportPage<T> page, string metric)
    {
        decimal value = page.Totals.FirstOrDefault(total => total.Metric == metric)?.Value ?? 0m;
        string format = metric is "ActivatedCardCount" or "RedemptionCount" or "ExpiringCards"
            ? "0"
            : "0.00";
        return NumberCell(value.ToString(format, CultureInfo.InvariantCulture));
    }

    private readonly record struct CsvCell(string? Value, bool IsNumeric)
    {
        public static implicit operator CsvCell(string? value) => new(value, false);
    }

    private static decimal SumBalanceKind(
        ExpiringCardReportRow row,
        CardPlanEntitlementKind kind)
        => row.RemainingBalances
            .Where(balance => balance.Kind == kind)
            .Sum(balance => balance.RemainingAmount);

    private static void AddProviderAggregate(
        IDictionary<Guid, ProviderAggregate> aggregates,
        RedemptionReportRow row)
    {
        if (aggregates.TryGetValue(row.ProviderId, out ProviderAggregate? current))
        {
            aggregates[row.ProviderId] = current with
            {
                RedeemedValue = current.RedeemedValue + row.RedeemedValue,
                RedemptionCount = current.RedemptionCount + row.RedemptionCount
            };
        }
        else
        {
            aggregates.Add(row.ProviderId, new ProviderAggregate(
                row.ProviderId,
                row.ProviderName,
                row.RedeemedValue,
                row.RedemptionCount));
        }
    }

    private static void AddCategoryAggregate(
        IDictionary<Guid, CategoryAggregate> aggregates,
        RedemptionReportRow row)
    {
        if (aggregates.TryGetValue(row.CategoryId, out CategoryAggregate? current))
        {
            aggregates[row.CategoryId] = current with
            {
                RedeemedValue = current.RedeemedValue + row.RedeemedValue,
                RedemptionCount = current.RedemptionCount + row.RedemptionCount
            };
        }
        else
        {
            aggregates.Add(row.CategoryId, new CategoryAggregate(
                row.CategoryId,
                row.CategoryName,
                row.RedeemedValue,
                row.RedemptionCount));
        }
    }

    private sealed record ReportExecution(
        ReportDateRange? Range,
        DateTimeOffset AsOf,
        UtcPeriod? ExpiryPeriod,
        DateOnly? EffectiveFrom,
        DateOnly? EffectiveTo);

    private sealed record CsvExportPlan(
        string Header,
        int RowCount,
        Func<StreamWriter, CancellationToken, Task> WriteRowsAsync);

    private sealed record PendingCardEvent(DateTimeOffset PurchasedAt, decimal PricePaid);

    private sealed record SaleEvent(
        DateTimeOffset ActivatedAt,
        UserCardStatus Status,
        Guid PlanGroupId,
        string PlanGroupName,
        Guid PlanId,
        string PlanName,
        Guid? CategoryId,
        string CategoryName,
        decimal PricePaid);

    private sealed record SalesGroupKey(
        Guid PlanGroupId,
        string PlanGroupName,
        Guid PlanId,
        string PlanName,
        Guid? CategoryId,
        string CategoryName);

    private sealed record RedemptionEvent(
        DateTimeOffset CreatedAt,
        Guid ProviderId,
        string ProviderName,
        Guid BranchId,
        string BranchName,
        Guid CategoryId,
        string CategoryName,
        Guid CashierUserId,
        RedemptionStatus Status,
        decimal TotalAmount);

    private sealed record RedemptionGroupKey(
        Guid ProviderId,
        string ProviderName,
        Guid BranchId,
        string BranchName,
        Guid CategoryId,
        string CategoryName,
        Guid CashierUserId,
        RedemptionStatus Status);

    private sealed record BalanceEvent(
        Guid UserId,
        string UserDisplayName,
        string UserEmail,
        Guid CardId,
        string PlanName,
        Guid BalanceId,
        CardPlanEntitlementKind Kind,
        Guid? CategoryId,
        string CategoryName,
        decimal RemainingAmount,
        DateTimeOffset? ExpiresAt,
        DateTimeOffset? ActivatedAt,
        UserCardStatus CardStatus);

    private sealed record PlanAggregate(
        Guid PlanId,
        string PlanName,
        int ActivatedCardCount,
        decimal Revenue);

    private sealed record ProviderAggregate(
        Guid ProviderId,
        string ProviderName,
        decimal RedeemedValue,
        int RedemptionCount);

    private sealed record SettlementSummaryEvent(
        Guid ProviderId,
        string ProviderName,
        SettlementStatus Status,
        decimal GrossAmount,
        decimal CommissionAmount,
        decimal NetAmount);

    private sealed record CategoryAggregate(
        Guid CategoryId,
        string CategoryName,
        decimal RedeemedValue,
        int RedemptionCount);
}
