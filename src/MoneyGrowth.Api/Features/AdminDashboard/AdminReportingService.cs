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
    private const string AllCategories = "All categories";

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
        int newUsers = await db.Users.AsNoTracking().CountAsync(user =>
            user.CreatedAt >= range.UtcPeriod.Start &&
            user.CreatedAt < range.UtcPeriod.End,
            ct);
        PendingSalesMetric pendingSales = await GetPendingSalesAsync(range, ct);

        IQueryable<UserCard> soldCards = SoldCardsQuery(range);
        ReportTotals sales = await GetSalesTotalsAsync(soldCards, ct);
        List<TopPlanMetric> topPlans = await GetTopPlansAsync(soldCards, limit, ct);

        IQueryable<Redemption> redemptions = RedemptionsQuery(range, new AdminReportFilters(null, null, null, null));
        ReportTotals redeemed = await GetRedemptionTotalsAsync(redemptions, ct);
        List<TopProviderMetric> topProviders = await GetTopProvidersAsync(redemptions, limit, ct);
        List<TopCategoryMetric> topCategories = await GetTopCategoriesAsync(redemptions, limit, ct);
        decimal redeemedFromCancelledCards = await redemptions
            .Where(redemption => redemption.Lines.Any(line => line.Allocations.Any(allocation =>
                allocation.UserCardBalance.UserCard.Status == UserCardStatus.Cancelled)))
            .SumAsync(redemption => redemption.TotalAmount, ct);
        int activeProviders = await db.Providers.AsNoTracking()
            .CountAsync(provider => provider.IsActive, ct);
        IReadOnlyList<BalanceKindTotal> liability =
            await GetBalanceTotalsByKindAndCategoryAsync(now, ct);

        IQueryable<UserCard> expiringCards = ExpiringCardsQuery(
            now,
            new UtcPeriod(now, now.AddDays(30)),
            includeEmpty: false);
        int expiringCardCount = await expiringCards.CountAsync(ct);
        IReadOnlyList<BalanceKindTotal> expiringLiability =
            await GetExpiringLiabilityAsync(expiringCards, now, ct);

        return new AdminDashboardResponse(
            range.From,
            range.To,
            now,
            newUsers,
            pendingSales,
            sales.Count,
            SettlementMath.RoundMoney(sales.Amount),
            SettlementMath.RoundMoney(redeemed.Amount),
            redeemed.Count,
            SettlementMath.RoundMoney(redeemedFromCancelledCards),
            activeProviders,
            new DashboardTopList<TopProviderMetric>(
                "RedeemedValue",
                "currency",
                SettlementMath.RoundMoney(redeemed.Amount),
                topProviders),
            new DashboardTopList<TopCategoryMetric>(
                "RedeemedValue",
                "currency",
                SettlementMath.RoundMoney(redeemed.Amount),
                topCategories),
            new DashboardTopList<TopPlanMetric>(
                "ActivatedCardCount",
                "cards",
                sales.Count,
                topPlans),
            liability,
            expiringCardCount,
            expiringLiability);
    }

    public async Task<AdminReportPage<SalesReportRow>> GetSalesAsync(
        AdminReportFilters filters,
        CancellationToken ct)
    {
        ReportExecution execution = CreateExecution("sales", filters);
        (int page, int pageSize) = Paging.Normalize(filters.Page, filters.PageSize);
        ReportDateRange range = execution.Range!.Value;
        IQueryable<UserCard> cards = SoldCardsQuery(range);
        ReportTotals totals = await GetSalesTotalsAsync(cards, ct);
        IQueryable<SalesGroup> groups = SalesGroupsQuery(range);
        int totalRows = await groups.CountAsync(ct);
        List<SalesGroup> items = await OrderSalesGroups(groups)
            .Skip(Paging.Offset(page, pageSize))
            .Take(pageSize)
            .ToListAsync(ct);

        return new AdminReportPage<SalesReportRow>(
            Metadata(execution, "ActivatedAt"),
            items.Select(ToSalesRow).ToList(),
            page,
            pageSize,
            totalRows,
            [
                new ReportMetricTotal("ActivatedCardCount", "cards", totals.Count),
                new ReportMetricTotal("Revenue", "currency", SettlementMath.RoundMoney(totals.Amount))
            ]);
    }

    public async Task<AdminReportPage<RedemptionReportRow>> GetRedemptionsAsync(
        AdminReportFilters filters,
        CancellationToken ct)
    {
        ReportExecution execution = CreateExecution("redemptions", filters);
        (int page, int pageSize) = Paging.Normalize(filters.Page, filters.PageSize);
        ReportDateRange range = execution.Range!.Value;
        IQueryable<Redemption> redemptions = RedemptionsQuery(range, filters);
        ReportTotals totals = await GetRedemptionTotalsAsync(redemptions, ct);
        IQueryable<RedemptionGroup> groups = RedemptionGroupsQuery(range, filters);
        int totalRows = await groups.CountAsync(ct);
        List<RedemptionGroup> items = await OrderRedemptionGroups(groups)
            .Skip(Paging.Offset(page, pageSize))
            .Take(pageSize)
            .ToListAsync(ct);

        return new AdminReportPage<RedemptionReportRow>(
            Metadata(execution, "CreatedAt"),
            items.Select(ToRedemptionRow).ToList(),
            page,
            pageSize,
            totalRows,
            [
                new ReportMetricTotal("RedemptionCount", "redemptions", totals.Count),
                new ReportMetricTotal("RedeemedValue", "currency", SettlementMath.RoundMoney(totals.Amount))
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
        (int page, int pageSize) = Paging.Normalize(filters.Page, filters.PageSize);
        IQueryable<UserCardBalance> balances = BalancesQuery(filters, execution.Range, execution.AsOf);
        var totals = await balances
            .GroupBy(balance => balance.Kind)
            .Select(group => new
            {
                Kind = group.Key,
                Count = group.Count(),
                Amount = group.Sum(balance => balance.RemainingAmount)
            })
            .ToListAsync(ct);
        List<BalanceReportRow> items = await BalanceRowsQuery(balances)
            .Skip(Paging.Offset(page, pageSize))
            .Take(pageSize)
            .ToListAsync(ct);

        return new AdminReportPage<BalanceReportRow>(
            Metadata(execution, "ActivatedAt"),
            items,
            page,
            pageSize,
            totals.Sum(total => total.Count),
            Enum.GetValues<CardPlanEntitlementKind>()
                .Select(kind => new ReportMetricTotal(
                    kind.ToString(),
                    UnitFor(kind),
                    totals.SingleOrDefault(total => total.Kind == kind)?.Amount ?? 0m))
                .ToList());
    }

    public async Task<AdminReportPage<ExpiringCardReportRow>> GetExpiringCardsAsync(
        AdminReportFilters filters,
        CancellationToken ct)
    {
        ReportExecution execution = CreateExecution("expiring-cards", filters);
        PagedResult<UserCard> cards = await ExpiringCardDetailsQuery(
                execution.AsOf,
                execution.ExpiryPeriod!.Value,
                filters.IncludeEmpty)
            .ToPagedResultAsync(filters.Page, filters.PageSize, ct);
        Dictionary<Guid, string> categoryNames = await GetCategoryNamesAsync(ct);

        return new AdminReportPage<ExpiringCardReportRow>(
            Metadata(execution, "ExpiresAt"),
            cards.Items
                .Select(card => ToExpiringCardRow(card, execution.AsOf, categoryNames))
                .ToList(),
            cards.Page,
            cards.PageSize,
            cards.TotalCount,
            [new ReportMetricTotal("ExpiringCards", "cards", cards.TotalCount)]);
    }

    public async Task<AdminReportPage<SettlementSummaryReportRow>> GetSettlementSummaryAsync(
        AdminReportFilters filters,
        CancellationToken ct)
    {
        ReportExecution execution = CreateExecution("settlements-summary", filters);
        IQueryable<Settlement> settlements = SettlementsQuery(
            execution.Range!.Value,
            filters.ProviderId,
            filters.Status);
        decimal totalAmount = await settlements.SumAsync(settlement => settlement.TotalAmount, ct);
        decimal unpaidAmount = await settlements
            .Where(settlement => settlement.Status != SettlementStatus.Paid)
            .SumAsync(settlement => settlement.TotalAmount, ct);

        // Status is stored as text, so its workflow order has to be spelled out.
        PagedResult<SettlementSummaryGroup> groups = await SettlementGroupsQuery(settlements)
            .OrderBy(group => group.ProviderName)
            .ThenBy(group => group.Status == SettlementStatus.Draft
                ? 0
                : group.Status == SettlementStatus.Approved ? 1 : 2)
            .ToPagedResultAsync(filters.Page, filters.PageSize, ct);

        return new AdminReportPage<SettlementSummaryReportRow>(
            Metadata(execution, "SettlementPeriod"),
            groups.Items.Select(ToSettlementSummaryRow).ToList(),
            groups.Page,
            groups.PageSize,
            groups.TotalCount,
            [
                new ReportMetricTotal("TotalAmount", "currency", SettlementMath.RoundMoney(totalAmount)),
                new ReportMetricTotal("UnpaidAmountOwed", "currency", SettlementMath.RoundMoney(unpaidAmount))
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
                "RowType,ProviderId,ProviderName,Status,SettlementCount,TotalAmount,UnpaidAmountOwed",
                GetSettlementSummaryAsync,
                (metadata, token) => GetSettlementSummaryCsvRowsAsync(filters, metadata, token),
                (row, _) => CsvRow(
                    "DATA",
                    row.ProviderId.ToString("D"),
                    row.ProviderName,
                    row.Status.ToString(),
                    NumberCell(row.SettlementCount.ToString(CultureInfo.InvariantCulture)),
                    NumberCell(Money(row.TotalAmount)),
                    NumberCell(Money(row.UnpaidAmountOwed))),
                page => [
                    CsvRow(
                        "TOTAL",
                        "",
                        "",
                        "",
                        "",
                        MetricValue(page, "TotalAmount"),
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

    private async IAsyncEnumerable<SalesReportRow> GetSalesCsvRowsAsync(
        ReportMetadata metadata,
        [EnumeratorCancellation] CancellationToken ct)
    {
        ReportDateRange range = ResolveMetadataRange(metadata);
        await foreach (SalesGroup group in OrderSalesGroups(SalesGroupsQuery(range))
            .AsAsyncEnumerable()
            .WithCancellation(ct))
        {
            yield return ToSalesRow(group);
        }
    }

    private async IAsyncEnumerable<RedemptionReportRow> GetRedemptionsCsvRowsAsync(
        AdminReportFilters filters,
        ReportMetadata metadata,
        [EnumeratorCancellation] CancellationToken ct)
    {
        ReportDateRange range = ResolveMetadataRange(metadata);
        await foreach (RedemptionGroup group in OrderRedemptionGroups(RedemptionGroupsQuery(range, filters))
            .AsAsyncEnumerable()
            .WithCancellation(ct))
        {
            yield return ToRedemptionRow(group);
        }
    }

    private IAsyncEnumerable<BalanceReportRow> GetBalancesCsvRowsAsync(
        AdminReportFilters filters,
        ReportMetadata metadata,
        CancellationToken ct)
        => BalanceRowsQuery(BalancesQuery(
                filters,
                ReportDateRange.ResolveOptional(metadata.From, metadata.To, timeProvider),
                metadata.AsOf ?? timeProvider.GetUtcNow()))
            .AsAsyncEnumerable();

    private async IAsyncEnumerable<ExpiringCardReportRow> GetExpiringCardsCsvRowsAsync(
        AdminReportFilters filters,
        ReportMetadata metadata,
        [EnumeratorCancellation] CancellationToken ct)
    {
        DateTimeOffset asOf = metadata.AsOf ?? timeProvider.GetUtcNow();
        UtcPeriod window = filters.From is not null || filters.To is not null
            ? ResolveMetadataRange(metadata).UtcPeriod
            : new UtcPeriod(asOf, asOf.AddDays(filters.Days ?? 30));
        Dictionary<Guid, string> categoryNames = await GetCategoryNamesAsync(ct);
        await foreach (UserCard card in ExpiringCardDetailsQuery(asOf, window, filters.IncludeEmpty)
            .AsAsyncEnumerable()
            .WithCancellation(ct))
        {
            yield return ToExpiringCardRow(card, asOf, categoryNames);
        }
    }

    private async IAsyncEnumerable<SettlementSummaryReportRow> GetSettlementSummaryCsvRowsAsync(
        AdminReportFilters filters,
        ReportMetadata metadata,
        [EnumeratorCancellation] CancellationToken ct)
    {
        IQueryable<Settlement> settlements = SettlementsQuery(
            ResolveMetadataRange(metadata),
            filters.ProviderId,
            filters.Status);
        await foreach (SettlementSummaryGroup group in SettlementGroupsQuery(settlements)
            .OrderBy(group => group.ProviderName)
            .ThenBy(group => group.Status)
            .AsAsyncEnumerable()
            .WithCancellation(ct))
        {
            yield return ToSettlementSummaryRow(group);
        }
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
        var pending = await db.UserCards.AsNoTracking()
            .Where(card =>
                card.Status == UserCardStatus.PendingPayment &&
                card.PurchasedAt >= range.UtcPeriod.Start &&
                card.PurchasedAt < range.UtcPeriod.End)
            .GroupBy(_ => 1)
            .Select(group => new { Count = group.Count(), Amount = group.Sum(card => card.PricePaid) })
            .FirstOrDefaultAsync(ct);
        return new PendingSalesMetric(
            pending?.Count ?? 0,
            SettlementMath.RoundMoney(pending?.Amount ?? 0m));
    }

    /// <summary>Must match <see cref="AdminDashboardMetricCalculator.IncludesRevenueCard"/>.</summary>
    private IQueryable<UserCard> SoldCardsQuery()
        => db.UserCards.AsNoTracking()
            .Where(card => card.Status == UserCardStatus.Active || card.Status == UserCardStatus.Expired);

    private IQueryable<UserCard> SoldCardsQuery(ReportDateRange range)
        => SoldCardsQuery()
            .Where(card =>
                card.ActivatedAt >= range.UtcPeriod.Start &&
                card.ActivatedAt < range.UtcPeriod.End);

    private static async Task<ReportTotals> GetSalesTotalsAsync(
        IQueryable<UserCard> cards,
        CancellationToken ct)
        => await cards
            .GroupBy(_ => 1)
            .Select(group => new ReportTotals(group.Count(), group.Sum(card => card.PricePaid)))
            .FirstOrDefaultAsync(ct) ?? ReportTotals.Empty;

    private async Task<List<TopPlanMetric>> GetTopPlansAsync(
        IQueryable<UserCard> soldCards,
        int limit,
        CancellationToken ct)
    {
        string ordinal = db.OrdinalCollation;
        var plans = await soldCards
            .GroupBy(card => card.CardPlanId)
            .Select(group => new
            {
                PlanId = group.Key,
                Count = group.Count(),
                Revenue = group.Sum(card => card.PricePaid)
            })
            .Select(plan => new
            {
                plan.PlanId,
                plan.Count,
                plan.Revenue,
                // The name is a snapshot on each card, so a renamed plan is listed under its first name in the range.
                Name = soldCards
                    .Where(card => card.CardPlanId == plan.PlanId)
                    .OrderBy(card => card.ActivatedAt)
                    .ThenBy(card => card.Id)
                    .Select(card => card.PlanName)
                    .First()
            })
            .OrderByDescending(plan => plan.Count)
            .ThenByDescending(plan => plan.Revenue)
            .ThenBy(plan => EF.Functions.Collate(plan.Name, ordinal))
            .ThenBy(plan => plan.PlanId)
            .Take(limit)
            .ToListAsync(ct);
        return plans
            .Select(plan => new TopPlanMetric(
                plan.PlanId,
                plan.Name,
                plan.Count,
                SettlementMath.RoundMoney(plan.Revenue)))
            .ToList();
    }

    /// <summary>Must match <see cref="AdminDashboardMetricCalculator.IncludesRedemption"/>.</summary>
    private IQueryable<Redemption> RedemptionsQuery(ReportDateRange range, AdminReportFilters filters)
        => RedemptionsQuery(filters)
            .Where(redemption =>
                redemption.CreatedAt >= range.UtcPeriod.Start &&
                redemption.CreatedAt < range.UtcPeriod.End);

    private IQueryable<Redemption> RedemptionsQuery(AdminReportFilters filters)
    {
        IQueryable<Redemption> redemptions = db.Redemptions.AsNoTracking();
        if (!filters.IncludeReversed)
        {
            redemptions = redemptions.Where(redemption => redemption.Status == RedemptionStatus.Completed);
        }

        if (filters.ProviderId is { } providerId)
        {
            redemptions = redemptions.Where(redemption => redemption.ProviderId == providerId);
        }

        if (filters.BranchId is { } branchId)
        {
            redemptions = redemptions.Where(redemption => redemption.BranchId == branchId);
        }

        if (filters.CategoryId is { } categoryId)
        {
            redemptions = redemptions.Where(redemption => redemption.Provider.CategoryId == categoryId);
        }

        if (filters.CashierUserId is { } cashierUserId)
        {
            redemptions = redemptions.Where(redemption => redemption.CashierUserId == cashierUserId);
        }

        if (filters.RedemptionStatus is { } status)
        {
            redemptions = redemptions.Where(redemption => redemption.Status == status);
        }

        return redemptions;
    }

    private static async Task<ReportTotals> GetRedemptionTotalsAsync(
        IQueryable<Redemption> redemptions,
        CancellationToken ct)
        => await redemptions
            .GroupBy(_ => 1)
            .Select(group => new ReportTotals(
                group.Count(),
                group.Sum(redemption => redemption.TotalAmount)))
            .FirstOrDefaultAsync(ct) ?? ReportTotals.Empty;

    private async Task<List<TopProviderMetric>> GetTopProvidersAsync(
        IQueryable<Redemption> redemptions,
        int limit,
        CancellationToken ct)
    {
        string ordinal = db.OrdinalCollation;
        var providers = await redemptions
            .GroupBy(redemption => new { redemption.ProviderId, redemption.Provider.Name })
            .Select(group => new
            {
                group.Key.ProviderId,
                group.Key.Name,
                Value = group.Sum(redemption => redemption.TotalAmount),
                Count = group.Count()
            })
            .OrderByDescending(provider => provider.Value)
            .ThenByDescending(provider => provider.Count)
            .ThenBy(provider => EF.Functions.Collate(provider.Name, ordinal))
            .Take(limit)
            .ToListAsync(ct);
        return providers
            .Select(provider => new TopProviderMetric(
                provider.ProviderId,
                provider.Name,
                SettlementMath.RoundMoney(provider.Value),
                provider.Count))
            .ToList();
    }

    private async Task<List<TopCategoryMetric>> GetTopCategoriesAsync(
        IQueryable<Redemption> redemptions,
        int limit,
        CancellationToken ct)
    {
        string ordinal = db.OrdinalCollation;
        var categories = await redemptions
            .GroupBy(redemption => new { redemption.Provider.CategoryId, redemption.Provider.Category.Name })
            .Select(group => new
            {
                group.Key.CategoryId,
                group.Key.Name,
                Value = group.Sum(redemption => redemption.TotalAmount),
                Count = group.Count()
            })
            .OrderByDescending(category => category.Value)
            .ThenByDescending(category => category.Count)
            .ThenBy(category => EF.Functions.Collate(category.Name, ordinal))
            .Take(limit)
            .ToListAsync(ct);
        return categories
            .Select(category => new TopCategoryMetric(
                category.CategoryId,
                category.Name,
                SettlementMath.RoundMoney(category.Value),
                category.Count))
            .ToList();
    }

    private async Task<IReadOnlyList<BalanceKindTotal>> GetBalanceTotalsByKindAndCategoryAsync(
        DateTimeOffset now,
        CancellationToken ct)
    {
        var groups = await (
            from balance in BalancesQuery(new AdminReportFilters(null, null, null, null), range: null, now)
            join category in db.Categories.AsNoTracking()
                on balance.CategoryId equals (Guid?)category.Id into categories
            from category in categories.DefaultIfEmpty()
            group balance.RemainingAmount by new
            {
                balance.Kind,
                balance.CategoryId,
                CategoryName = category == null ? AllCategories : category.Name
            }
            into grouped
            select new { grouped.Key, Amount = grouped.Sum() })
            .ToListAsync(ct);

        var totals = new LiabilityMetricAccumulator();
        foreach (var group in groups)
        {
            totals.Add(
                group.Key.Kind,
                group.Key.CategoryId,
                group.Key.CategoryName,
                group.Amount,
                UserCardStatus.Active,
                expiresAt: null,
                now);
        }

        return totals.ToTotals();
    }

    private async Task<IReadOnlyList<BalanceKindTotal>> GetExpiringLiabilityAsync(
        IQueryable<UserCard> expiringCards,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var groups = await expiringCards
            .SelectMany(card => card.Balances)
            .Where(balance => balance.RemainingAmount > 0m)
            .GroupBy(balance => new { balance.Kind, balance.CategoryId })
            .Select(group => new { group.Key, Amount = group.Sum(balance => balance.RemainingAmount) })
            .ToListAsync(ct);
        Dictionary<Guid, string> categoryNames = await GetCategoryNamesAsync(ct);

        var totals = new LiabilityMetricAccumulator();
        foreach (var group in groups)
        {
            totals.Add(
                group.Key.Kind,
                group.Key.CategoryId,
                CategoryName(group.Key.CategoryId, categoryNames),
                group.Amount,
                UserCardStatus.Active,
                expiresAt: null,
                now);
        }

        return totals.ToTotals();
    }

    /// <summary>
    /// The days alone limit the range. Repeating the whole range as a filter makes SQL Server read all of it for
    /// every day.
    /// </summary>
    private IQueryable<SalesGroup> SalesGroupsQuery(ReportDateRange range)
        => from row in db.CairoDays(range.From, range.To).JoinRows(
               db,
               day => SoldCardsQuery().Where(card => card.ActivatedAt >= day.Start && card.ActivatedAt < day.End))
           let card = row.Row
           join category in db.Categories.AsNoTracking()
               on card.CategoryId equals (Guid?)category.Id into categoryRows
           from category in categoryRows.DefaultIfEmpty()
           group card by new
           {
               row.DayStart,
               card.CardPlanGroupId,
               card.GroupName,
               card.CardPlanId,
               card.PlanName,
               card.CategoryId,
               CategoryName = category == null ? AllCategories : category.Name
           }
           into grouped
           select new SalesGroup
           {
               DayStart = grouped.Key.DayStart,
               PlanGroupId = grouped.Key.CardPlanGroupId,
               PlanGroupName = grouped.Key.GroupName,
               PlanId = grouped.Key.CardPlanId,
               PlanName = grouped.Key.PlanName,
               CategoryId = grouped.Key.CategoryId,
               CategoryName = grouped.Key.CategoryName,
               Count = grouped.Count(),
               Revenue = grouped.Sum(card => card.PricePaid)
           };

    private IQueryable<SalesGroup> OrderSalesGroups(IQueryable<SalesGroup> groups)
    {
        string ordinal = db.OrdinalCollation;
        return groups
            .OrderBy(group => group.DayStart)
            .ThenBy(group => EF.Functions.Collate(group.PlanGroupName, ordinal))
            .ThenBy(group => EF.Functions.Collate(group.PlanName, ordinal))
            .ThenBy(group => EF.Functions.Collate(group.CategoryName, ordinal))
            .ThenBy(group => group.PlanGroupId)
            .ThenBy(group => group.PlanId)
            .ThenBy(group => group.CategoryId);
    }

    private static SalesReportRow ToSalesRow(SalesGroup group)
        => new(
            CairoPeriodResolver.CairoDate(group.DayStart),
            group.PlanGroupId,
            group.PlanGroupName,
            group.PlanId,
            group.PlanName,
            group.CategoryId,
            group.CategoryName,
            group.Count,
            SettlementMath.RoundMoney(group.Revenue));

    /// <inheritdoc cref="SalesGroupsQuery"/>
    private IQueryable<RedemptionGroup> RedemptionGroupsQuery(ReportDateRange range, AdminReportFilters filters)
        => from row in db.CairoDays(range.From, range.To).JoinRows(
               db,
               day => RedemptionsQuery(filters).Where(redemption =>
                   redemption.CreatedAt >= day.Start && redemption.CreatedAt < day.End))
           let redemption = row.Row
           group redemption by new
           {
               row.DayStart,
               redemption.ProviderId,
               ProviderName = redemption.Provider.Name,
               redemption.BranchId,
               BranchName = redemption.Branch.Name,
               redemption.Provider.CategoryId,
               CategoryName = redemption.Provider.Category.Name,
               redemption.CashierUserId,
               redemption.Status
           }
           into grouped
           select new RedemptionGroup
           {
               DayStart = grouped.Key.DayStart,
               ProviderId = grouped.Key.ProviderId,
               ProviderName = grouped.Key.ProviderName,
               BranchId = grouped.Key.BranchId,
               BranchName = grouped.Key.BranchName,
               CategoryId = grouped.Key.CategoryId,
               CategoryName = grouped.Key.CategoryName,
               CashierUserId = grouped.Key.CashierUserId,
               Status = grouped.Key.Status,
               Count = grouped.Count(),
               Value = grouped.Sum(redemption => redemption.TotalAmount)
           };

    private IQueryable<RedemptionGroup> OrderRedemptionGroups(IQueryable<RedemptionGroup> groups)
    {
        string ordinal = db.OrdinalCollation;
        return groups
            .OrderBy(group => group.DayStart)
            .ThenBy(group => EF.Functions.Collate(group.ProviderName, ordinal))
            .ThenBy(group => EF.Functions.Collate(group.BranchName, ordinal))
            .ThenBy(group => EF.Functions.Collate(group.CategoryName, ordinal))
            // As text, because SQL Server does not sort uniqueidentifier values the way .NET sorts a Guid.
            .ThenBy(group => group.CashierUserId.ToString())
            .ThenBy(group => group.Status)
            .ThenBy(group => group.BranchId);
    }

    private static RedemptionReportRow ToRedemptionRow(RedemptionGroup group)
        => new(
            CairoPeriodResolver.CairoDate(group.DayStart),
            group.ProviderId,
            group.ProviderName,
            group.BranchId,
            group.BranchName,
            group.CategoryId,
            group.CategoryName,
            group.CashierUserId,
            group.Status,
            group.Count,
            SettlementMath.RoundMoney(group.Value));

    /// <summary>Must match <see cref="AdminDashboardMetricCalculator.IncludesLiability"/>.</summary>
    private IQueryable<UserCardBalance> BalancesQuery(
        AdminReportFilters filters,
        ReportDateRange? range,
        DateTimeOffset now)
    {
        IQueryable<UserCardBalance> balances = db.UserCardBalances.AsNoTracking()
            .Where(balance => balance.RemainingAmount > 0m);
        balances = filters.IncludeExpired
            ? balances.Where(balance =>
                balance.UserCard.Status == UserCardStatus.Active ||
                balance.UserCard.Status == UserCardStatus.Expired)
            : balances.Where(balance =>
                balance.UserCard.Status == UserCardStatus.Active &&
                (balance.UserCard.ExpiresAt == null || balance.UserCard.ExpiresAt > now));
        if (filters.Kind is { } kind)
        {
            balances = balances.Where(balance => balance.Kind == kind);
        }

        if (filters.CategoryId is { } categoryId)
        {
            balances = balances.Where(balance => balance.CategoryId == categoryId);
        }

        if (filters.MinAmount is { } minAmount)
        {
            balances = balances.Where(balance => balance.RemainingAmount >= minAmount);
        }

        if (range is { } activationRange)
        {
            balances = balances.Where(balance =>
                balance.UserCard.ActivatedAt >= activationRange.UtcPeriod.Start &&
                balance.UserCard.ActivatedAt < activationRange.UtcPeriod.End);
        }

        return balances;
    }

    private IQueryable<BalanceReportRow> BalanceRowsQuery(IQueryable<UserCardBalance> balances)
        => from balance in balances
           join category in db.Categories.AsNoTracking()
               on balance.CategoryId equals (Guid?)category.Id into categories
           from category in categories.DefaultIfEmpty()
           orderby balance.UserCard.UserId, balance.UserCardId, balance.Id
           select new BalanceReportRow(
               balance.UserCard.UserId,
               balance.UserCard.User.DisplayName ?? string.Empty,
               balance.UserCard.User.Email ?? string.Empty,
               balance.UserCardId,
               balance.UserCard.PlanName,
               balance.Id,
               balance.Kind,
               balance.CategoryId,
               category == null ? AllCategories : category.Name,
               balance.RemainingAmount,
               balance.UserCard.ExpiresAt);

    private IQueryable<UserCard> ExpiringCardsQuery(
        DateTimeOffset now,
        UtcPeriod window,
        bool includeEmpty)
    {
        IQueryable<UserCard> cards = db.UserCards.AsNoTracking()
            .Where(card =>
                card.Status == UserCardStatus.Active &&
                card.ExpiresAt > now &&
                card.ExpiresAt >= window.Start &&
                card.ExpiresAt < window.End);
        return includeEmpty
            ? cards
            : cards.Where(card => card.Balances.Any(balance => balance.RemainingAmount > 0m));
    }

    private IQueryable<UserCard> ExpiringCardDetailsQuery(
        DateTimeOffset now,
        UtcPeriod window,
        bool includeEmpty)
        => ExpiringCardsQuery(now, window, includeEmpty)
            .Include(card => card.User)
            .Include(card => card.Balances)
            .OrderBy(card => card.ExpiresAt)
            .ThenBy(card => card.Id);

    private Task<Dictionary<Guid, string>> GetCategoryNamesAsync(CancellationToken ct)
        => db.Categories.AsNoTracking()
            .ToDictionaryAsync(category => category.Id, category => category.Name, ct);

    private static string CategoryName(Guid? categoryId, Dictionary<Guid, string> categoryNames)
        => categoryId is { } id
            ? categoryNames.GetValueOrDefault(id, id.ToString("D"))
            : AllCategories;

    private static ExpiringCardReportRow ToExpiringCardRow(
        UserCard card,
        DateTimeOffset now,
        Dictionary<Guid, string> categoryNames)
    {
        DateTimeOffset expiresAt = card.ExpiresAt!.Value;
        return new ExpiringCardReportRow(
            card.Id,
            card.UserId,
            card.User.DisplayName ?? string.Empty,
            card.User.Email ?? string.Empty,
            card.PlanName,
            expiresAt,
            CairoPeriodResolver.CairoDate(expiresAt).DayNumber -
                CairoPeriodResolver.CairoDate(now).DayNumber,
            card.Balances
                .Where(balance => balance.RemainingAmount > 0m)
                .GroupBy(balance => (balance.Kind, balance.CategoryId))
                .Select(group => new BalanceKindTotal(
                    group.Key.Kind,
                    group.Key.CategoryId,
                    CategoryName(group.Key.CategoryId, categoryNames),
                    UnitFor(group.Key.Kind),
                    group.Sum(balance => balance.RemainingAmount)))
                .OrderBy(balance => balance.Kind)
                .ThenBy(balance => balance.CategoryName, StringComparer.Ordinal)
                .ToList());
    }

    private IQueryable<Settlement> SettlementsQuery(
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

        return settlements;
    }

    private static IQueryable<SettlementSummaryGroup> SettlementGroupsQuery(IQueryable<Settlement> settlements)
        => settlements
            .GroupBy(settlement => new
            {
                settlement.ProviderId,
                ProviderName = settlement.Provider.Name,
                settlement.Status
            })
            .Select(group => new SettlementSummaryGroup
            {
                ProviderId = group.Key.ProviderId,
                ProviderName = group.Key.ProviderName,
                Status = group.Key.Status,
                Count = group.Count(),
                TotalAmount = group.Sum(settlement => settlement.TotalAmount)
            });

    private static SettlementSummaryReportRow ToSettlementSummaryRow(SettlementSummaryGroup group)
        => new(
            group.ProviderId,
            group.ProviderName,
            group.Status,
            group.Count,
            group.TotalAmount,
            group.Status == SettlementStatus.Paid ? 0m : group.TotalAmount);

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

    private static string UnitFor(CardPlanEntitlementKind kind)
        => kind == CardPlanEntitlementKind.ServiceUnits ? "units" : "currency";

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

    /// <summary>Totals over every matching row, not only the returned page.</summary>
    private sealed record ReportTotals(int Count, decimal Amount)
    {
        public static readonly ReportTotals Empty = new(0, 0m);
    }

    // The group types use initializers, not constructors, so that EF can order by their properties.
    private sealed class SalesGroup
    {
        public DateTimeOffset DayStart { get; init; }
        public Guid PlanGroupId { get; init; }
        public required string PlanGroupName { get; init; }
        public Guid PlanId { get; init; }
        public required string PlanName { get; init; }
        public Guid? CategoryId { get; init; }
        public required string CategoryName { get; init; }
        public int Count { get; init; }
        public decimal Revenue { get; init; }
    }

    private sealed class RedemptionGroup
    {
        public DateTimeOffset DayStart { get; init; }
        public Guid ProviderId { get; init; }
        public required string ProviderName { get; init; }
        public Guid BranchId { get; init; }
        public required string BranchName { get; init; }
        public Guid CategoryId { get; init; }
        public required string CategoryName { get; init; }
        public Guid CashierUserId { get; init; }
        public RedemptionStatus Status { get; init; }
        public int Count { get; init; }
        public decimal Value { get; init; }
    }

    private sealed class SettlementSummaryGroup
    {
        public Guid ProviderId { get; init; }
        public required string ProviderName { get; init; }
        public SettlementStatus Status { get; init; }
        public int Count { get; init; }
        public decimal TotalAmount { get; init; }
    }
}
