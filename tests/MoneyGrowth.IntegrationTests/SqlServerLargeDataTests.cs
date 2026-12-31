using System.Data.SqlTypes;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Pagination;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.AdminDashboard;
using MoneyGrowth.Api.Features.Cards;
using MoneyGrowth.Api.Features.Notifications;
using MoneyGrowth.Api.Features.Settlements;
using MoneyGrowth.Api.Persistence;
using Xunit.Abstractions;

namespace MoneyGrowth.IntegrationTests;

/// <summary>
/// Compares every endpoint that filters, sorts, pages or aggregates in SQL with the same answer computed in memory,
/// the way the endpoints used to do it.
/// </summary>
public sealed class SqlServerLargeDataTests(ITestOutputHelper output)
{
    /// <summary>
    /// A number from 0.1 to 1 that shrinks the large data set for a machine with little memory. CI leaves it
    /// unset and runs the full size.
    /// </summary>
    private const string ScaleVariable = "LARGE_DATA_TEST_SCALE";

    /// <summary>
    /// Only catches a query that stops scaling. It is deliberately far above the local timings, so that a slow or
    /// busy CI runner does not fail the test.
    /// </summary>
    private static readonly TimeSpan CallBudget = TimeSpan.FromSeconds(10);
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    [SqlServerFact]
    public Task SmallDataSet_EveryPageMatchesTheInMemoryAnswer()
        => RunAsync(
            new LargeDataSize(
                LedgerEntries: 150,
                Redemptions: 160,
                OtherCards: 60,
                OtherSettlements: 45,
                AuditLogs: 40,
                Notifications: 30),
            pageSize: 7,
            allPages: true);

    [SqlServerFact]
    public Task LargeDataSet_ReturnsTheRightPageAndTotalsWithinTheTimeBudget()
    {
        double scale = GetScale();
        int Scaled(int count) => (int)(count * scale);
        return RunAsync(
            new LargeDataSize(
                LedgerEntries: Scaled(50_000),
                Redemptions: Scaled(20_000),
                OtherCards: Scaled(10_000),
                OtherSettlements: Scaled(500),
                AuditLogs: Scaled(20_000),
                Notifications: Scaled(5_000)),
            pageSize: 20,
            allPages: false);
    }

    private static double GetScale()
    {
        string? value = Environment.GetEnvironmentVariable(ScaleVariable);
        if (string.IsNullOrWhiteSpace(value))
        {
            return 1;
        }

        // Below 10% some reports may have no rows to compare.
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double scale) &&
            scale is >= 0.1 and <= 1
                ? scale
                : throw new InvalidOperationException($"{ScaleVariable} must be a number from 0.1 to 1.");
    }

    private async Task RunAsync(LargeDataSize size, int pageSize, bool allPages)
    {
        var total = Stopwatch.StartNew();
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await using var factory = new SqlServerApiFactory(
            database.ConnectionString,
            new FixedTimeProvider(now),
            reportExportPermitLimit: 10_000,
            reportViewPermitLimit: 10_000);
        (HttpClient admin, Guid adminId) = await CreateUserAsync(factory, Roles.Admin);
        (HttpClient customer, Guid customerId) = await CreateUserAsync(factory, Roles.User);
        (HttpClient owner, Guid ownerId) = await CreateUserAsync(factory, Roles.Provider);
        (_, Guid otherCustomerId) = await CreateUserAsync(factory, Roles.User);
        (_, Guid otherOwnerId) = await CreateUserAsync(factory, Roles.Provider);

        var data = new LargeDataSet(
            size,
            new LargeDataUsers(adminId, customerId, otherCustomerId, ownerId, otherOwnerId),
            now);
        var stopwatch = Stopwatch.StartNew();
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            await data.InsertAsync(
                scope.ServiceProvider.GetRequiredService<AppDbContext>(),
                database.ConnectionString);
        }

        output.WriteLine(
            $"{size.LedgerEntries} ledger entries and {size.Redemptions} redemptions for one customer and provider, " +
            $"seeded in {stopwatch.ElapsedMilliseconds} ms. Budget per call: {CallBudget.TotalSeconds:0} s.");
        output.WriteLine("   first  repeat  call");
        var run = new Run(data, now, pageSize, allPages);
        await CheckWalletAsync(run, customer, customerId);
        await CheckProviderAsync(run, owner);
        await CheckAdminListsAsync(run, admin, customer, customerId);
        await CheckReportsAsync(run, admin);
        await CheckDashboardAsync(run, admin);
        await CheckSettlementGenerationAsync(run, admin);
        output.WriteLine($"Total: {total.Elapsed.TotalSeconds:0.0} s, without dropping the database.");
    }

    private async Task CheckWalletAsync(Run run, HttpClient customer, Guid customerId)
    {
        LedgerEntry[] own = NewestFirst(
            run.Data.Ledger.Where(entry => entry.UserCardBalance.UserCard.UserId == customerId),
            entry => entry.CreatedAt,
            entry => entry.Id);
        await CheckPagesAsync<LedgerEntry, LedgerEntryResponse>(
            run, customer, "/api/wallet/transactions", own, entry => entry.Id, row => row.Id);

        UserCard card = own[0].UserCardBalance.UserCard;
        // Both limits are the exact time of an entry, because the range includes them.
        DateTimeOffset from = own[own.Length * 3 / 4].CreatedAt;
        DateTimeOffset to = own[own.Length / 4].CreatedAt;
        await CheckPagesAsync<LedgerEntry, LedgerEntryResponse>(
            run,
            customer,
            $"/api/wallet/transactions?cardId={card.Id}&from={Instant(from)}&to={Instant(to)}",
            own.Where(entry =>
                entry.UserCardBalance.UserCardId == card.Id &&
                entry.CreatedAt >= from &&
                entry.CreatedAt <= to),
            entry => entry.Id,
            row => row.Id);

        List<UserCardResponse> cards =
            await GetAsync<List<UserCardResponse>>(customer, "/api/cards/my");
        UserCard[] ownCards = NewestFirst(
            run.Data.Cards.Where(item => item.UserId == customerId),
            item => item.PurchasedAt,
            item => item.Id);
        AssertSame(
            ownCards.Select(item => new { item.Id, Balances = item.Balances.Select(balance => balance.Id).Order() }),
            cards.Select(item => new { item.Id, Balances = item.Balances.Select(balance => balance.Id) }));

        WalletSummaryResponse summary =
            await GetAsync<WalletSummaryResponse>(customer, "/api/wallet/summary");
        UserCardBalance[] usable = ownCards
            .Where(item => item.Status == UserCardStatus.Active && IsUnexpired(item, run.Now))
            .SelectMany(item => item.Balances)
            .ToArray();
        Assert.Equal(SumKind(usable, CardPlanEntitlementKind.GoodsCredit), summary.GoodsBalance);
        Assert.Equal(SumKind(usable, CardPlanEntitlementKind.ServiceCredit), summary.ServiceBalance);
        Assert.Equal(
            SumKind(usable, CardPlanEntitlementKind.ServiceUnits),
            summary.ServiceUnits.Sum(item => item.Units));
    }

    private async Task CheckProviderAsync(Run run, HttpClient owner)
    {
        Redemption[] own = NewestFirst(
            run.Data.Redemptions.Where(item => item.ProviderId == run.Data.Provider.Id),
            item => item.CreatedAt,
            item => item.Id);
        Task CheckAsync(string query, Func<Redemption, bool> filter)
            => CheckPagesAsync<Redemption, ProviderTransactionResponse>(
                run,
                owner,
                "/api/provider/transactions" + query,
                own.Where(filter),
                ToTransaction);

        DateTimeOffset from = own[own.Length / 2].CreatedAt;
        DateTimeOffset to = own[own.Length / 5].CreatedAt;
        Redemption sample = own[0];
        await CheckAsync(string.Empty, _ => true);
        await CheckAsync(
            $"?from={Instant(from)}&to={Instant(to)}",
            item => item.CreatedAt >= from && item.CreatedAt <= to);
        await CheckAsync("?status=Reversed", item => item.Status == RedemptionStatus.Reversed);
        await CheckAsync(
            $"?branchId={sample.BranchId}&cashierUserId={sample.CashierUserId}",
            item => item.BranchId == sample.BranchId && item.CashierUserId == sample.CashierUserId);

        ProviderDashboardResponse dashboard =
            await GetAsync<ProviderDashboardResponse>(owner, "/api/provider/dashboard");
        AssertSame(ExpectedProviderDashboard(own, run.Now), dashboard);

        await CheckPagesAsync<Settlement, SettlementResponse>(
            run,
            owner,
            "/api/provider/settlements",
            NewestFirst(
                run.Data.Settlements.Where(item =>
                    item.ProviderId == run.Data.Provider.Id &&
                    !item.IsDeleted &&
                    item.Status != SettlementStatus.Draft),
                item => item.PeriodStartUtc,
                item => item.Id),
            item => new
            {
                item.Id,
                item.TotalAmount,
                Redemptions = LineIds(item, SettlementLineKind.Redemption),
                Adjustments = LineIds(item, SettlementLineKind.ReversalAdjustment)
            },
            row => new
            {
                row.Id,
                row.TotalAmount,
                Redemptions = row.RedemptionLines.Select(line => line.Id),
                Adjustments = row.ReversalAdjustments.Select(line => line.Id)
            });
    }

    private async Task CheckAdminListsAsync(Run run, HttpClient admin, HttpClient customer, Guid customerId)
    {
        Settlement[] settlements = NewestFirst(
            run.Data.Settlements.Where(item => !item.IsDeleted),
            item => item.CreatedAt,
            item => item.Id);
        await CheckPagesAsync<Settlement, SettlementResponse>(
            run, admin, "/api/admin/settlements", settlements, item => item.Id, row => row.Id);
        DateOnly today = CairoPeriodResolver.CairoDate(run.Now);
        DateOnly start = today.AddDays(-300);
        DateOnly end = today.AddDays(-100);
        await CheckPagesAsync<Settlement, SettlementResponse>(
            run,
            admin,
            $"/api/admin/settlements?periodStart={Day(start)}&periodEnd={Day(end)}&status=Paid",
            settlements.Where(item =>
                item.Status == SettlementStatus.Paid && item.PeriodStart <= end && item.PeriodEnd >= start),
            item => item.Id,
            row => row.Id);

        UserCard[] cards = NewestFirst(run.Data.Cards, item => item.PurchasedAt, item => item.Id);
        await CheckPagesAsync<UserCard, UserCardResponse>(
            run,
            admin,
            "/api/admin/cards",
            cards,
            item => new { item.Id, Balances = item.Balances.Select(balance => balance.Id).Order() },
            row => new { row.Id, Balances = row.Balances.Select(balance => balance.Id) });
        await CheckPagesAsync<UserCard, UserCardResponse>(
            run,
            admin,
            "/api/admin/cards?status=Active&plan=GOLD",
            cards.Where(item =>
                item.Status == UserCardStatus.Active &&
                item.PlanName.Contains("gold", StringComparison.OrdinalIgnoreCase)),
            item => item.Id,
            row => row.Id);
        await CheckPagesAsync<UserCard, UserCardResponse>(
            run,
            admin,
            $"/api/admin/cards?userId={customerId}",
            cards.Where(item => item.UserId == customerId),
            item => item.Id,
            row => row.Id);

        await CheckPagesAsync<AdminAuditLog, AdminAuditLogResponse>(
            run,
            admin,
            $"/api/admin/audit-logs?action=LargeB&from={Day(today.AddDays(-200))}&to={Day(today)}",
            NewestFirst(
                run.Data.AuditLogs.Where(item =>
                    item.Action == "LargeB" &&
                    CairoPeriodResolver.CairoDate(item.CreatedAt) >= today.AddDays(-200)),
                item => item.CreatedAt,
                item => item.Id),
            item => item.Id,
            row => row.Id);
        await CheckPagesAsync<Notification, NotificationResponse>(
            run,
            customer,
            "/api/notifications",
            NewestFirst(run.Data.Notifications, item => item.CreatedAt, item => item.Id),
            item => item.Id,
            row => row.Id);

        AdminUserDetailsResponse user =
            await GetAsync<AdminUserDetailsResponse>(admin, $"/api/admin/users/{customerId}");
        Assert.Equal(new AdminUserCardSummary(4, 0, 2, 1, 1), user.Cards);
        Assert.Equal(
            NewestFirst(
                run.Data.Redemptions.Where(item => item.UserId == customerId),
                item => item.CreatedAt,
                item => item.Id)
                .Take(5)
                .Select(item => item.Id),
            user.LastRedemptions.Select(item => item.Id));
        await CheckPagesAsync<LedgerEntry, AdminUserLedgerEntryResponse>(
            run,
            admin,
            $"/api/admin/users/{customerId}/ledger",
            run.Data.Ledger
                .Where(entry => entry.UserCardBalance.UserCard.UserId == customerId)
                .OrderByDescending(entry => new SqlGuid(entry.Id)),
            entry => entry.Id,
            row => row.Id);
    }

    private async Task CheckReportsAsync(Run run, HttpClient admin)
    {
        DateOnly today = CairoPeriodResolver.CairoDate(run.Now);
        // The whole year crosses both daylight saving changes.
        foreach (DateOnly from in new[] { today.AddDays(-29), today.AddDays(-365) })
        {
            string range = $"?from={Day(from)}&to={Day(today)}";
            UserCard[] sold = run.Data.Cards.Where(card => IsSold(card, from, today)).ToArray();
            SalesReportRow[] sales = sold
                .GroupBy(card => new
                {
                    Day = CairoPeriodResolver.CairoDate(card.ActivatedAt!.Value),
                    card.CardPlanGroupId,
                    card.GroupName,
                    card.CardPlanId,
                    card.PlanName,
                    card.CategoryId
                })
                .Select(group => new SalesReportRow(
                    group.Key.Day,
                    group.Key.CardPlanGroupId,
                    group.Key.GroupName,
                    group.Key.CardPlanId,
                    group.Key.PlanName,
                    group.Key.CategoryId,
                    run.CategoryName(group.Key.CategoryId),
                    group.Count(),
                    group.Sum(card => card.PricePaid)))
                .OrderBy(row => row.Day)
                .ThenBy(row => row.PlanGroupName, StringComparer.Ordinal)
                .ThenBy(row => row.PlanName, StringComparer.Ordinal)
                .ThenBy(row => row.CategoryName, StringComparer.Ordinal)
                .ToArray();
            await CheckReportAsync(
                run,
                admin,
                "/api/admin/reports/sales" + range,
                sales,
                [
                    new ReportMetricTotal("ActivatedCardCount", "cards", sold.Length),
                    new ReportMetricTotal("Revenue", "currency", sold.Sum(card => card.PricePaid))
                ]);

            Redemption[] redemptions = run.Data.Redemptions
                .Where(item => CairoPeriodResolver.CairoDate(item.CreatedAt) >= from)
                .ToArray();
            await CheckReportAsync(
                run,
                admin,
                $"/api/admin/reports/redemptions{range}&includeReversed=true",
                ExpectedRedemptionRows(run, redemptions),
                RedemptionTotals(redemptions));
            Redemption[] filtered = redemptions
                .Where(item =>
                    item.Status == RedemptionStatus.Completed && item.ProviderId == run.Data.Provider.Id)
                .ToArray();
            await CheckReportAsync(
                run,
                admin,
                $"/api/admin/reports/redemptions{range}&providerId={run.Data.Provider.Id}",
                ExpectedRedemptionRows(run, filtered),
                RedemptionTotals(filtered));
            // The provider is the only one in its category, so both filters select the same redemptions.
            string byCategory = $"/api/admin/reports/redemptions{range}&categoryId={run.Data.Provider.CategoryId}";
            await CheckReportAsync(
                run,
                admin,
                byCategory,
                ExpectedRedemptionRows(run, filtered),
                RedemptionTotals(filtered));
            await CheckCsvAsync(admin, byCategory, ExpectedRedemptionRows(run, filtered).Length);
            await CheckCsvAsync(admin, "/api/admin/reports/sales" + range, sales.Length);

            Settlement[] settlements = run.Data.Settlements
                .Where(item => !item.IsDeleted && item.PeriodStart <= today && item.PeriodEnd >= from)
                .ToArray();
            await CheckReportAsync(
                run,
                admin,
                "/api/admin/reports/settlements-summary" + range,
                settlements
                    .GroupBy(item => new { item.ProviderId, item.Provider.Name, item.Status })
                    .Select(group => new SettlementSummaryReportRow(
                        group.Key.ProviderId,
                        group.Key.Name,
                        group.Key.Status,
                        group.Count(),
                        group.Sum(item => item.TotalAmount),
                        group.Key.Status == SettlementStatus.Paid ? 0m : group.Sum(item => item.TotalAmount)))
                    .OrderBy(row => row.ProviderName)
                    .ThenBy(row => row.Status)
                    .ToArray(),
                [
                    new ReportMetricTotal("TotalAmount", "currency", settlements.Sum(item => item.TotalAmount)),
                    new ReportMetricTotal(
                        "UnpaidAmountOwed",
                        "currency",
                        settlements
                            .Where(item => item.Status != SettlementStatus.Paid)
                            .Sum(item => item.TotalAmount))
                ]);
        }

        UserCardBalance[] balances = OutstandingBalances(run)
            .OrderBy(item => new SqlGuid(item.UserCard.UserId))
            .ThenBy(item => new SqlGuid(item.UserCardId))
            .ThenBy(item => new SqlGuid(item.Id))
            .ToArray();
        await CheckReportAsync(
            run,
            admin,
            "/api/admin/reports/balances",
            balances,
            Enum.GetValues<CardPlanEntitlementKind>()
                .Select(kind => new ReportMetricTotal(
                    kind.ToString(),
                    kind == CardPlanEntitlementKind.ServiceUnits ? "units" : "currency",
                    SumKind(balances, kind)))
                .ToArray(),
            item => new { item.Id, item.RemainingAmount, Category = run.CategoryName(item.CategoryId) },
            (BalanceReportRow row) => new { Id = row.BalanceId, row.RemainingAmount, Category = row.CategoryName });

        UserCard[] expiring = ExpiringCards(run);
        await CheckReportAsync(
            run,
            admin,
            "/api/admin/reports/expiring-cards",
            expiring,
            [new ReportMetricTotal("ExpiringCards", "cards", expiring.Length)],
            card => new { card.Id, card.ExpiresAt, Remaining = card.Balances.Sum(item => item.RemainingAmount) },
            (ExpiringCardReportRow row) => new
            {
                Id = row.CardId,
                ExpiresAt = (DateTimeOffset?)row.ExpiresAt,
                Remaining = row.RemainingBalances.Sum(item => item.RemainingAmount)
            });
    }

    private async Task CheckDashboardAsync(Run run, HttpClient admin)
    {
        DateOnly today = CairoPeriodResolver.CairoDate(run.Now);
        foreach (DateOnly from in new[] { today.AddDays(-29), today.AddDays(-365) })
        {
            AdminDashboardResponse dashboard = await GetAsync<AdminDashboardResponse>(
                admin,
                $"/api/admin/dashboard?from={Day(from)}&to={Day(today)}");
            UserCard[] pending = run.Data.Cards
                .Where(card =>
                    card.Status == UserCardStatus.PendingPayment &&
                    CairoPeriodResolver.CairoDate(card.PurchasedAt) >= from)
                .ToArray();
            UserCard[] sold = run.Data.Cards.Where(card => IsSold(card, from, today)).ToArray();
            Redemption[] redeemed = run.Data.Redemptions
                .Where(item =>
                    item.Status == RedemptionStatus.Completed &&
                    CairoPeriodResolver.CairoDate(item.CreatedAt) >= from)
                .ToArray();
            decimal redeemedValue = redeemed.Sum(item => item.TotalAmount);
            UserCard[] expiring = ExpiringCards(run);
            AssertSame(
                new
                {
                    PendingSales = new PendingSalesMetric(pending.Length, pending.Sum(card => card.PricePaid)),
                    Sold = sold.Length,
                    Revenue = sold.Sum(card => card.PricePaid),
                    RedeemedValue = redeemedValue,
                    Redemptions = redeemed.Length,
                    FromCancelled = redeemed
                        .Where(item => item.Lines
                            .SelectMany(line => line.Allocations)
                            .Any(allocation =>
                                allocation.UserCardBalance.UserCard.Status == UserCardStatus.Cancelled))
                        .Sum(item => item.TotalAmount),
                    ActiveProviders = 2,
                    TopProviders = redeemed
                        .GroupBy(item => item.Provider)
                        .Select(group => new TopProviderMetric(
                            group.Key.Id,
                            group.Key.Name,
                            group.Sum(item => item.TotalAmount),
                            group.Count()))
                        .OrderByDescending(item => item.RedeemedValue),
                    TopCategories = redeemed
                        .GroupBy(item => item.Provider.Category)
                        .Select(group => new TopCategoryMetric(
                            group.Key.Id,
                            group.Key.Name,
                            group.Sum(item => item.TotalAmount),
                            group.Count()))
                        .OrderByDescending(item => item.RedeemedValue),
                    TopPlans = sold
                        .GroupBy(card => new { card.CardPlanId, card.PlanName })
                        .Select(group => new TopPlanMetric(
                            group.Key.CardPlanId,
                            group.Key.PlanName,
                            group.Count(),
                            group.Sum(card => card.PricePaid)))
                        .OrderByDescending(item => item.ActivatedCardCount)
                        .ThenByDescending(item => item.Revenue),
                    Liability = KindTotals(run, OutstandingBalances(run)),
                    ExpiringCards = expiring.Length,
                    ExpiringLiability = KindTotals(run, expiring.SelectMany(card => card.Balances))
                },
                new
                {
                    dashboard.PendingSales,
                    Sold = dashboard.ActivatedCardsSold,
                    dashboard.Revenue,
                    RedeemedValue = dashboard.TotalRedeemedValue,
                    Redemptions = dashboard.RedemptionCount,
                    FromCancelled = dashboard.RedeemedFromCancelledCards,
                    dashboard.ActiveProviders,
                    TopProviders = dashboard.TopProviders.Items,
                    TopCategories = dashboard.TopCategories.Items,
                    TopPlans = dashboard.TopPlans.Items,
                    Liability = dashboard.OutstandingLiability,
                    ExpiringCards = dashboard.CardsExpiringInNext30Days,
                    ExpiringLiability = dashboard.ExpiringLiabilityInNext30Days
                });
        }
    }

    /// <summary>
    /// Settles one month of the busy provider. It also picks up every reversal of an already settled redemption that
    /// has no adjustment yet, whatever its date.
    /// </summary>
    private async Task CheckSettlementGenerationAsync(Run run, HttpClient admin)
    {
        DateOnly end = CairoPeriodResolver.CairoDate(run.Now).AddDays(-30);
        DateOnly start = end.AddDays(-29);
        var request = new GenerateSettlementRequest(run.Data.Provider.Id, start, end);
        UtcPeriod period = CairoPeriodResolver.ResolveInclusiveDates(start, end);
        Dictionary<Guid, decimal> expectedLines = run.Data.Redemptions
            .Where(item =>
                item.ProviderId == run.Data.Provider.Id &&
                item.Status == RedemptionStatus.Completed &&
                item.CreatedAt >= period.Start &&
                item.CreatedAt < period.End)
            .ToDictionary(item => item.Id, item => item.TotalAmount);
        SettlementLine[] settled = run.Data.Settlements.SelectMany(item => item.Lines).ToArray();
        HashSet<Guid> adjusted = settled
            .Where(line => line.Kind == SettlementLineKind.ReversalAdjustment)
            .Select(line => line.RedemptionId)
            .ToHashSet();
        Dictionary<Guid, decimal> expectedAdjustments = settled
            .Where(line =>
                line.Kind == SettlementLineKind.Redemption &&
                line.Redemption.Status == RedemptionStatus.Reversed &&
                !adjusted.Contains(line.RedemptionId))
            .ToDictionary(line => line.RedemptionId, line => -line.Amount);
        Assert.NotEmpty(expectedLines);
        Assert.NotEmpty(expectedAdjustments);

        var stopwatch = Stopwatch.StartNew();
        using HttpResponseMessage response =
            await admin.PostAsJsonAsync("/api/admin/settlements/generate", request);
        TimeSpan elapsed = stopwatch.Elapsed;
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, body);
        output.WriteLine(
            $"{elapsed.TotalMilliseconds,5:0} ms       -  POST /api/admin/settlements/generate " +
            $"({expectedLines.Count} redemptions, {expectedAdjustments.Count} adjustments)");
        Assert.True(elapsed < CallBudget, $"Settlement generation took {elapsed.TotalMilliseconds:0} ms.");

        SettlementResponse settlement = JsonSerializer.Deserialize<SettlementResponse>(body, JsonOptions)!;
        AssertSame(
            expectedLines.OrderBy(line => line.Key),
            settlement.RedemptionLines
                .Select(line => KeyValuePair.Create(line.RedemptionId, line.Amount))
                .OrderBy(line => line.Key));
        AssertSame(
            expectedAdjustments.OrderBy(line => line.Key),
            settlement.ReversalAdjustments
                .Select(line => KeyValuePair.Create(line.RedemptionId, line.Amount))
                .OrderBy(line => line.Key));
        Assert.All(settlement.ReversalAdjustments, line => Assert.Equal("Large data reversal", line.ReversalReason));
        Assert.Equal(expectedLines.Values.Sum() + expectedAdjustments.Values.Sum(), settlement.TotalAmount);

        using HttpResponseMessage overlap = await admin.PostAsJsonAsync(
            "/api/admin/settlements/generate",
            request with { PeriodStart = end, PeriodEnd = end });
        Assert.Equal(HttpStatusCode.Conflict, overlap.StatusCode);
        using HttpResponseMessage adjacent = await admin.PostAsJsonAsync(
            "/api/admin/settlements/generate",
            request with { PeriodStart = end.AddDays(1), PeriodEnd = end.AddDays(1) });
        Assert.Equal(HttpStatusCode.Created, adjacent.StatusCode);
        Assert.Empty((await adjacent.Content.ReadFromJsonAsync<SettlementResponse>(JsonOptions))!.ReversalAdjustments);
    }

    private Task CheckPagesAsync<TEntity, TRow>(
        Run run,
        HttpClient client,
        string path,
        IEnumerable<TEntity> expected,
        Func<TEntity, object> convertExpected,
        Func<TRow, object>? convertRow = null)
        => CheckAllPagesAsync(run, path, expected.ToArray(), convertExpected, async url =>
        {
            PagedResult<TRow> page = await GetAsync<PagedResult<TRow>>(client, url);
            return (page.Page, page.PageSize, page.TotalCount, page.Items
                .Select(row => convertRow is null ? row! : convertRow(row))
                .ToArray());
        });

    private async Task CheckCsvAsync(HttpClient client, string path, int expectedRows)
    {
        string csv = await GetTextAsync(client, path + "&format=csv");
        string[] lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(expectedRows, lines.Count(line => line.StartsWith("\"DATA\"", StringComparison.Ordinal)));
    }

    private Task CheckReportAsync<TRow>(
        Run run,
        HttpClient client,
        string path,
        TRow[] expected,
        ReportMetricTotal[] expectedTotals)
        where TRow : notnull
        => CheckReportAsync(run, client, path, expected, expectedTotals, row => row, (TRow row) => row);

    private Task CheckReportAsync<TEntity, TRow>(
        Run run,
        HttpClient client,
        string path,
        TEntity[] expected,
        ReportMetricTotal[] expectedTotals,
        Func<TEntity, object> convertExpected,
        Func<TRow, object> convertRow)
        => CheckAllPagesAsync(run, path, expected, convertExpected, async url =>
        {
            AdminReportPage<TRow> page = await GetAsync<AdminReportPage<TRow>>(client, url);
            AssertSame(expectedTotals, page.Totals);
            return (page.Page, page.PageSize, page.TotalCount, page.Items.Select(convertRow).ToArray());
        });

    private static async Task CheckAllPagesAsync<TEntity>(
        Run run,
        string path,
        TEntity[] expected,
        Func<TEntity, object> convertExpected,
        Func<string, Task<(int Page, int PageSize, int TotalCount, object[] Items)>> getPageAsync)
    {
        Assert.NotEmpty(expected);
        int lastPage = (expected.Length + run.PageSize - 1) / run.PageSize;
        IEnumerable<int> pages = run.AllPages
            ? Enumerable.Range(1, lastPage + 1)
            : new[] { 1, lastPage / 2 + 1, lastPage, lastPage + 1 }.Distinct();
        foreach (int page in pages)
        {
            string separator = path.Contains('?') ? "&" : "?";
            (int actualPage, int actualSize, int totalCount, object[] items) =
                await getPageAsync($"{path}{separator}page={page}&pageSize={run.PageSize}");
            Assert.Equal((page, run.PageSize, expected.Length), (actualPage, actualSize, totalCount));
            AssertSame(
                expected.Skip((page - 1) * run.PageSize).Take(run.PageSize).Select(convertExpected),
                items);
        }
    }

    /// <summary>
    /// Calls the endpoint twice. The budget applies to the faster call, so that compiling the query for the first
    /// time or a pause of a shared test machine does not fail the test.
    /// </summary>
    private async Task<T> GetAsync<T>(HttpClient client, string url)
        => JsonSerializer.Deserialize<T>(await GetTextAsync(client, url), JsonOptions)!;

    private async Task<string> GetTextAsync(HttpClient client, string url)
    {
        var elapsed = new TimeSpan[2];
        string body = string.Empty;
        for (int attempt = 0; attempt < elapsed.Length; attempt++)
        {
            var stopwatch = Stopwatch.StartNew();
            using HttpResponseMessage response = await client.GetAsync(url);
            body = await response.Content.ReadAsStringAsync();
            elapsed[attempt] = stopwatch.Elapsed;
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {response.StatusCode} {body}");
        }

        output.WriteLine($"{elapsed[0].TotalMilliseconds,5:0} ms {elapsed[1].TotalMilliseconds,4:0} ms  GET {url}");
        Assert.True(elapsed.Min() < CallBudget, $"{url} took {elapsed.Min().TotalMilliseconds:0} ms.");
        return body;
    }

    private static IEnumerable<Guid> LineIds(Settlement settlement, SettlementLineKind kind)
        => settlement.Lines
            .Where(line => line.Kind == kind)
            .OrderBy(line => line.CreatedAt)
            .ThenBy(line => line.Id)
            .Select(line => line.Id);

    private static object ToTransaction(Redemption redemption)
        => new ProviderTransactionResponse(
            redemption.Id,
            redemption.CreatedAt,
            redemption.BranchId,
            redemption.Branch.Name,
            redemption.CashierUserId,
            "Large data test",
            redemption.TotalAmount,
            redemption.Status,
            redemption.Lines
                .OrderBy(line => line.CreatedAt)
                .ThenBy(line => line.Id)
                .Select(line => new ProviderTransactionLineResponse(
                    line.CatalogItemId,
                    line.ItemNameSnapshot,
                    line.Type,
                    line.Quantity,
                    line.UnitPriceSnapshot,
                    line.LineTotal))
                .ToList());

    private static ProviderDashboardResponse ExpectedProviderDashboard(Redemption[] redemptions, DateTimeOffset now)
    {
        DateOnly today = CairoPeriodResolver.CairoDate(now);
        Redemption[] Window(int days) => redemptions
            .Where(item =>
                item.Status == RedemptionStatus.Completed &&
                CairoPeriodResolver.CairoDate(item.CreatedAt) > today.AddDays(-days))
            .ToArray();
        RedemptionWindowSummary Summary(int days)
            => new(Window(days).Length, Window(days).Sum(item => item.TotalAmount));

        Redemption[] last30Days = Window(30);
        ProviderTopItem[] items = last30Days
            .SelectMany(item => item.Lines)
            .GroupBy(line => line.CatalogItemId)
            .Select(group => new ProviderTopItem(
                group.Key,
                group.MaxBy(line => line.CreatedAt)!.ItemNameSnapshot,
                group.Sum(line => line.Quantity),
                group.Sum(line => line.LineTotal)))
            .OrderBy(item => item.ItemName, StringComparer.Ordinal)
            .ToArray();
        return new ProviderDashboardResponse(
            Summary(1),
            Summary(7),
            Summary(30),
            last30Days
                .GroupBy(item => item.Branch)
                .Select(group => new ProviderBranchSummary(
                    group.Key.Id,
                    group.Key.Name,
                    group.Count(),
                    group.Sum(item => item.TotalAmount)))
                .OrderByDescending(item => item.GrossAmount)
                .ToList(),
            items.OrderByDescending(item => item.Quantity).ThenByDescending(item => item.Amount).Take(5).ToList(),
            items.OrderByDescending(item => item.Amount).ThenByDescending(item => item.Quantity).Take(5).ToList());
    }

    private static RedemptionReportRow[] ExpectedRedemptionRows(Run run, IEnumerable<Redemption> redemptions)
        => redemptions
            .GroupBy(item => new
            {
                Day = CairoPeriodResolver.CairoDate(item.CreatedAt),
                item.Provider,
                item.Branch,
                item.CashierUserId,
                item.Status
            })
            .Select(group => new RedemptionReportRow(
                group.Key.Day,
                group.Key.Provider.Id,
                group.Key.Provider.Name,
                group.Key.Branch.Id,
                group.Key.Branch.Name,
                group.Key.Provider.CategoryId,
                run.CategoryName(group.Key.Provider.CategoryId),
                group.Key.CashierUserId,
                group.Key.Status,
                group.Count(),
                group.Sum(item => item.TotalAmount)))
            .OrderBy(row => row.Day)
            .ThenBy(row => row.ProviderName, StringComparer.Ordinal)
            .ThenBy(row => row.BranchName, StringComparer.Ordinal)
            .ThenBy(row => row.CategoryName, StringComparer.Ordinal)
            .ThenBy(row => row.CashierUserId)
            .ThenBy(row => row.Status)
            .ThenBy(row => new SqlGuid(row.BranchId))
            .ToArray();

    private static ReportMetricTotal[] RedemptionTotals(Redemption[] redemptions)
        =>
        [
            new ReportMetricTotal("RedemptionCount", "redemptions", redemptions.Length),
            new ReportMetricTotal("RedeemedValue", "currency", redemptions.Sum(item => item.TotalAmount))
        ];

    private static bool IsSold(UserCard card, DateOnly from, DateOnly to)
        => card.Status is UserCardStatus.Active or UserCardStatus.Expired &&
            CairoPeriodResolver.CairoDate(card.ActivatedAt!.Value) >= from &&
            CairoPeriodResolver.CairoDate(card.ActivatedAt!.Value) <= to;

    private static bool IsUnexpired(UserCard card, DateTimeOffset now)
        => card.ExpiresAt is null || card.ExpiresAt > now;

    private static UserCardBalance[] OutstandingBalances(Run run)
        => run.Data.Balances
            .Where(item =>
                item.RemainingAmount > 0m &&
                item.UserCard.Status == UserCardStatus.Active &&
                IsUnexpired(item.UserCard, run.Now))
            .ToArray();

    private static UserCard[] ExpiringCards(Run run)
        => run.Data.Cards
            .Where(card =>
                card.Status == UserCardStatus.Active &&
                card.ExpiresAt > run.Now &&
                card.ExpiresAt < run.Now.AddDays(30) &&
                card.Balances.Any(balance => balance.RemainingAmount > 0m))
            .OrderBy(card => card.ExpiresAt)
            .ThenBy(card => new SqlGuid(card.Id))
            .ToArray();

    private static decimal SumKind(IEnumerable<UserCardBalance> balances, CardPlanEntitlementKind kind)
        => balances.Where(item => item.Kind == kind).Sum(item => item.RemainingAmount);

    private static IEnumerable<BalanceKindTotal> KindTotals(Run run, IEnumerable<UserCardBalance> balances)
        => balances
            .Where(item => item.RemainingAmount > 0m)
            .GroupBy(item => (item.Kind, item.CategoryId))
            .Select(group => new BalanceKindTotal(
                group.Key.Kind,
                group.Key.CategoryId,
                run.CategoryName(group.Key.CategoryId),
                group.Key.Kind == CardPlanEntitlementKind.ServiceUnits ? "units" : "currency",
                group.Sum(item => item.RemainingAmount)))
            .OrderBy(item => item.Kind)
            .ThenBy(item => item.CategoryName, StringComparer.Ordinal);

    /// <summary>Equal times are ordered by id the way SQL Server compares uniqueidentifier values.</summary>
    private static T[] NewestFirst<T>(IEnumerable<T> rows, Func<T, DateTimeOffset> time, Func<T, Guid> id)
        => rows.OrderByDescending(time).ThenByDescending(row => new SqlGuid(id(row))).ToArray();

    private static void AssertSame(object expected, object actual)
        => Assert.Equal(
            JsonSerializer.Serialize(expected, JsonOptions),
            JsonSerializer.Serialize(actual, JsonOptions));

    private static string Instant(DateTimeOffset value)
        => Uri.EscapeDataString(value.ToString("O", CultureInfo.InvariantCulture));

    private static string Day(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task<(HttpClient Client, Guid Id)> CreateUserAsync(SqlServerApiFactory factory, string role)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AppUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        string email = $"large-{role.ToLowerInvariant()}-{Guid.NewGuid():N}@example.com";
        var user = new AppUser
        {
            Email = email,
            UserName = email,
            EmailConfirmed = true,
            DisplayName = "Large data test"
        };
        Assert.True((await users.CreateAsync(user, "UserPass1")).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        AccessToken token = scope.ServiceProvider.GetRequiredService<ITokenService>()
            .CreateAccessToken(user, [role]);
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return (client, user.Id);
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        options.Converters.Add(new NormalizedDecimalConverter());
        return options;
    }

    private sealed record Run(LargeDataSet Data, DateTimeOffset Now, int PageSize, bool AllPages)
    {
        public string CategoryName(Guid? categoryId)
            => categoryId is null
                ? "All categories"
                : Data.Categories.Single(category => category.Id == categoryId).Name;
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>Writes 10 and 10.00 the same way, because they are the same amount.</summary>
    private sealed class NormalizedDecimalConverter : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.GetDecimal();

        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.ToString("0.############", CultureInfo.InvariantCulture));
    }
}
