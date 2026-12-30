using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.BackgroundJobs;
using MoneyGrowth.Api.Common.Pagination;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.AdminDashboard;
using MoneyGrowth.Api.Features.Cards;
using MoneyGrowth.Api.Features.CardPlans;
using MoneyGrowth.Api.Features.Catalog;
using MoneyGrowth.Api.Features.Notifications;
using MoneyGrowth.Api.Features.Redemptions;
using MoneyGrowth.Api.Features.Settlements;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

public sealed class WholeSystemAcceptanceTests
{
    private const string InitialPassword = "TestPass123";
    private const string ChangedPassword = "ChangedPass123";
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    [Fact]
    public async Task WholeSystem_OperatesThroughTheHttpApi()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var factory = new ApiFactory();
        factory.ConfigureTestSettings(
            reportExportPermitLimit: 1000,
            timeProvider: clock,
            authPermitLimit: 1000,
            accountSecurityPermitLimit: 1000);
        await RunScenarioAsync(factory, clock);
    }

    [SqlServerFact]
    public async Task WholeSystem_OperatesThroughTheHttpApi_OnSqlServer()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var factory = new SqlServerApiFactory(
            database.ConnectionString,
            clock,
            accountSecurityPermitLimit: 1000,
            reportExportPermitLimit: 1000);
        await RunScenarioAsync(factory, clock);
    }

    private static async Task RunScenarioAsync(
        WebApplicationFactory<Program> factory,
        MutableTimeProvider clock)
    {
        await using var fixture = await ScenarioFixture.CreateAsync(factory, clock);
        ScenarioWorld world = fixture.World;
        ApiActor user = world.User;

        WalletSummaryResponse emptySummary = await fixture.GetAsUserAsync<WalletSummaryResponse>(
            user,
            "/api/wallet/summary").RequireOkAsync();
        Assert.Equal(0m, emptySummary.GoodsBalance);
        Assert.Equal(0m, emptySummary.ServiceBalance);

        ApiReply<UserCardResponse> purchaseReply = await fixture.PostAsUserAsync<UserCardResponse>(
            user,
            "/api/cards/purchase",
            new PurchaseCardRequest(world.LaundryPlan300.Id));
        Assert.Equal(HttpStatusCode.Created, purchaseReply.StatusCode);
        UserCardResponse laundryCard = purchaseReply.RequireValue();
        Assert.Equal(UserCardStatus.PendingPayment, laundryCard.Status);
        Assert.Empty(laundryCard.Balances);

        WalletSummaryResponse pendingSummary = await fixture.GetAsUserAsync<WalletSummaryResponse>(
            user,
            "/api/wallet/summary").RequireOkAsync();
        Assert.Equal(0m, pendingSummary.GoodsBalance);
        Assert.Equal(0m, pendingSummary.ServiceBalance);
        Assert.Empty(pendingSummary.ServiceUnits);

        UserCardResponse activatedLaundryCard =
            await fixture.PostAsAdminAsync<UserCardResponse>(
                $"/api/admin/cards/{laundryCard.Id}/activate").RequireOkAsync();
        UserCardResponse activatedAgain =
            await fixture.PostAsAdminAsync<UserCardResponse>(
                $"/api/admin/cards/{laundryCard.Id}/activate").RequireOkAsync();
        Assert.Equal(UserCardStatus.Active, activatedLaundryCard.Status);
        Assert.Equal(50m, Assert.Single(activatedLaundryCard.Balances).RemainingAmount);
        Assert.Equal(
            activatedLaundryCard.Balances.Select(balance => balance.Id),
            activatedAgain.Balances.Select(balance => balance.Id));

        PagedResult<LedgerEntryResponse> initialLedger =
            await fixture.GetAsUserAsync<PagedResult<LedgerEntryResponse>>(
                user,
                $"/api/wallet/transactions?cardId={laundryCard.Id}").RequireOkAsync();
        LedgerEntryResponse purchaseEntry = Assert.Single(initialLedger.Items);
        Assert.Equal(LedgerEntryType.Purchase, purchaseEntry.Type);
        Assert.Equal(50m, purchaseEntry.Amount);
        Assert.Equal(50m, purchaseEntry.BalanceAfter);

        WalletSummaryResponse laundrySummary = await fixture.GetAsUserAsync<WalletSummaryResponse>(
            user,
            "/api/wallet/summary").RequireOkAsync();
        Assert.Equal(0m, laundrySummary.GoodsBalance);
        Assert.Equal(0m, laundrySummary.ServiceBalance);
        ServiceUnitsBalanceResponse laundryUnits = Assert.Single(laundrySummary.ServiceUnits);
        Assert.Equal(world.LaundryCategory.Id, laundryUnits.CategoryId);
        Assert.Equal("WASH", laundryUnits.ServiceCode);
        Assert.Equal(50m, laundryUnits.Units);

        CreateRedemptionTokenResponse firstQr = await fixture.CreateQrAsync(user);
        fixture.QrTokens.Add(firstQr.Token);
        Assert.Equal(HttpStatusCode.OK, (
            await fixture.PostAsCashierAsync<RedemptionScanResponse>(
                world.LaundryCashier,
                "/api/provider/redemptions/scan",
                new RedemptionTokenRequest(firstQr.Token))).StatusCode);

        RedemptionQuoteResponse washQuote =
            await fixture.PostAsCashierAsync<RedemptionQuoteResponse>(
                world.LaundryCashier,
                "/api/provider/redemptions/quote",
                new RedemptionQuoteRequest(
                    firstQr.Token,
                    [new RedemptionItemRequest(world.WashItem.Id, 2)])).RequireOkAsync();
        Assert.Equal(20m, washQuote.TotalAmount);
        Assert.Equal(2, Assert.Single(washQuote.Lines).Quantity);

        const string sameKey = "acceptance-laundry-two-wash";
        ConfirmRedemptionRequest firstConfirmRequest = new(
            firstQr.Token,
            [new RedemptionItemRequest(world.WashItem.Id, 2)],
            sameKey);
        RedemptionResponse firstWashRedemption =
            await fixture.PostAsCashierAsync<RedemptionResponse>(
                world.LaundryCashier,
                "/api/provider/redemptions/confirm",
                firstConfirmRequest).RequireOkAsync();
        RedemptionResponse replayedWashRedemption =
            await fixture.PostAsCashierAsync<RedemptionResponse>(
                world.LaundryCashier,
                "/api/provider/redemptions/confirm",
                firstConfirmRequest).RequireOkAsync();
        Assert.Equal(firstWashRedemption.Id, replayedWashRedemption.Id);
        Assert.Equal(20m, firstWashRedemption.TotalAmount);

        WalletSummaryResponse afterTwoWash = await fixture.GetAsUserAsync<WalletSummaryResponse>(
            user,
            "/api/wallet/summary").RequireOkAsync();
        Assert.Equal(48m, Assert.Single(afterTwoWash.ServiceUnits).Units);

        PagedResult<LedgerEntryResponse> afterTwoWashLedger =
            await fixture.GetAsUserAsync<PagedResult<LedgerEntryResponse>>(
                user,
                $"/api/wallet/transactions?cardId={laundryCard.Id}").RequireOkAsync();
        LedgerEntryResponse washUnitsEntry = Assert.Single(
            afterTwoWashLedger.Items,
            entry =>
                entry.Type == LedgerEntryType.Redemption &&
                entry.ReferenceId == firstWashRedemption.Id);
        Assert.Equal(-2m, washUnitsEntry.Amount);
        Assert.Equal(48m, washUnitsEntry.BalanceAfter);

        ApiReply<RedemptionResponse> usedQrAttempt = await fixture.PostAsCashierAsync<RedemptionResponse>(
            world.LaundryCashier,
            "/api/provider/redemptions/confirm",
            new ConfirmRedemptionRequest(
                firstQr.Token,
                [new RedemptionItemRequest(world.WashItem.Id, 1)],
                "acceptance-used-qr-new-key"));
        Assert.Equal(HttpStatusCode.Conflict, usedQrAttempt.StatusCode);

        CreateRedemptionTokenResponse wrongCategoryQr = await fixture.CreateQrAsync(user);
        fixture.QrTokens.Add(wrongCategoryQr.Token);
        ApiReply<RedemptionResponse> wrongCategoryAttempt =
            await fixture.PostAsCashierAsync<RedemptionResponse>(
                world.SupermarketCashier,
                "/api/provider/redemptions/confirm",
                new ConfirmRedemptionRequest(
                    wrongCategoryQr.Token,
                    [new RedemptionItemRequest(world.MilkItem.Id, 1)],
                    "acceptance-laundry-card-at-supermarket"));
        Assert.Equal(HttpStatusCode.BadRequest, wrongCategoryAttempt.StatusCode);
        WalletSummaryResponse afterWrongCategory = await fixture.GetAsUserAsync<WalletSummaryResponse>(
            user,
            "/api/wallet/summary").RequireOkAsync();
        Assert.Equal(48m, Assert.Single(afterWrongCategory.ServiceUnits).Units);
        Assert.Equal(0m, afterWrongCategory.GoodsBalance);

        UserCardResponse groupPurchase = await fixture.PostAsUserAsync<UserCardResponse>(
            user,
            "/api/cards/purchase",
            new PurchaseCardRequest(world.GeneralPlan1000.Id)).RequireCreatedAsync();
        Assert.Equal(UserCardStatus.PendingPayment, groupPurchase.Status);
        Assert.Empty(groupPurchase.Balances);
        UserCardResponse activeGroupCard = await fixture.PostAsAdminAsync<UserCardResponse>(
            $"/api/admin/cards/{groupPurchase.Id}/activate").RequireOkAsync();
        Assert.Equal(UserCardStatus.Active, activeGroupCard.Status);
        Assert.Equal(1000m, activeGroupCard.Balances
            .Single(balance => balance.Kind == CardPlanEntitlementKind.GoodsCredit).RemainingAmount);
        Assert.Equal(250m, activeGroupCard.Balances
            .Single(balance => balance.Kind == CardPlanEntitlementKind.ServiceCredit).RemainingAmount);

        WalletSummaryResponse mixedStart = await fixture.GetAsUserAsync<WalletSummaryResponse>(
            user,
            "/api/wallet/summary").RequireOkAsync();
        Assert.Equal(1000m, mixedStart.GoodsBalance);
        Assert.Equal(250m, mixedStart.ServiceBalance);

        CreateRedemptionTokenResponse milkQr = await fixture.CreateQrAsync(user);
        fixture.QrTokens.Add(milkQr.Token);
        RedemptionResponse milkRedemption =
            await fixture.ConfirmAsync(
                world.SupermarketCashier,
                milkQr.Token,
                world.MilkItem.Id,
                3,
                "acceptance-milk-three");
        Assert.Equal(120m, milkRedemption.TotalAmount);
        WalletSummaryResponse afterMilk = await fixture.GetAsUserAsync<WalletSummaryResponse>(
            user,
            "/api/wallet/summary").RequireOkAsync();
        Assert.Equal(880m, afterMilk.GoodsBalance);
        Assert.Equal(250m, afterMilk.ServiceBalance);

        CreateRedemptionTokenResponse haircutQr = await fixture.CreateQrAsync(user);
        fixture.QrTokens.Add(haircutQr.Token);
        RedemptionResponse haircutRedemption =
            await fixture.ConfirmAsync(
                world.BarberCashier,
                haircutQr.Token,
                world.HaircutItem.Id,
                1,
                "acceptance-haircut-one");
        Assert.Equal(60m, haircutRedemption.TotalAmount);
        WalletSummaryResponse afterHaircut = await fixture.GetAsUserAsync<WalletSummaryResponse>(
            user,
            "/api/wallet/summary").RequireOkAsync();
        Assert.Equal(880m, afterHaircut.GoodsBalance);
        Assert.Equal(190m, afterHaircut.ServiceBalance);

        CreateRedemptionTokenResponse singleWashQr = await fixture.CreateQrAsync(user);
        fixture.QrTokens.Add(singleWashQr.Token);
        RedemptionResponse singleWashRedemption =
            await fixture.ConfirmAsync(
                world.LaundryCashier,
                singleWashQr.Token,
                world.WashItem.Id,
                1,
                "acceptance-wash-one");
        Assert.Equal(10m, singleWashRedemption.TotalAmount);
        WalletSummaryResponse afterSingleWash = await fixture.GetAsUserAsync<WalletSummaryResponse>(
            user,
            "/api/wallet/summary").RequireOkAsync();
        Assert.Equal(880m, afterSingleWash.GoodsBalance);
        Assert.Equal(190m, afterSingleWash.ServiceBalance);
        Assert.Equal(47m, Assert.Single(afterSingleWash.ServiceUnits).Units);

        CreateRedemptionTokenResponse insufficientQr = await fixture.CreateQrAsync(user);
        fixture.QrTokens.Add(insufficientQr.Token);
        for (int attempt = 1; attempt <= 5; attempt++)
        {
            ApiReply<RedemptionResponse> insufficient =
                await fixture.PostAsCashierAsync<RedemptionResponse>(
                    world.SupermarketCashier,
                    "/api/provider/redemptions/confirm",
                    new ConfirmRedemptionRequest(
                        insufficientQr.Token,
                        [new RedemptionItemRequest(world.MilkItem.Id, 100)],
                        $"acceptance-insufficient-{attempt}"));
            Assert.Equal(
                attempt == 5 ? HttpStatusCode.Locked : HttpStatusCode.BadRequest,
                insufficient.StatusCode);
        }
        WalletSummaryResponse afterInsufficient = await fixture.GetAsUserAsync<WalletSummaryResponse>(
            user,
            "/api/wallet/summary").RequireOkAsync();
        Assert.Equal(880m, afterInsufficient.GoodsBalance);
        Assert.Equal(190m, afterInsufficient.ServiceBalance);
        Assert.Equal(47m, Assert.Single(afterInsufficient.ServiceUnits).Units);

        CreateRedemptionTokenResponse freshAfterLock = await fixture.CreateQrAsync(user);
        fixture.QrTokens.Add(freshAfterLock.Token);
        Assert.Equal(HttpStatusCode.OK, (
            await fixture.PostAsCashierAsync<RedemptionScanResponse>(
                world.SupermarketCashier,
                "/api/provider/redemptions/scan",
                new RedemptionTokenRequest(freshAfterLock.Token))).StatusCode);

        DateTimeOffset originalNow = fixture.Clock.GetUtcNow();
        fixture.Clock.SetUtcNow(freshAfterLock.ExpiresAt.AddSeconds(1));
        ApiReply<RedemptionResponse> expiredQrAttempt =
            await fixture.PostAsCashierAsync<RedemptionResponse>(
                world.SupermarketCashier,
                "/api/provider/redemptions/confirm",
                new ConfirmRedemptionRequest(
                    freshAfterLock.Token,
                    [new RedemptionItemRequest(world.MilkItem.Id, 100)],
                    "acceptance-expired-qr"));
        Assert.Equal(HttpStatusCode.BadRequest, expiredQrAttempt.StatusCode);
        Assert.Equal(
            RedemptionTokenStatus.Expired,
            (await fixture.GetAsUserAsync<RedemptionTokenStatusResponse>(
                user,
                $"/api/redemptions/qr/{freshAfterLock.TokenId}/status").RequireOkAsync()).Status);

        fixture.Clock.SetUtcNow(originalNow);
        for (int attempt = 1; attempt <= 5; attempt++)
        {
            ApiReply<RedemptionResponse> businessFailure =
                await fixture.PostAsCashierAsync<RedemptionResponse>(
                    world.SupermarketCashier,
                    "/api/provider/redemptions/confirm",
                    new ConfirmRedemptionRequest(
                        freshAfterLock.Token,
                        [new RedemptionItemRequest(world.MilkItem.Id, 100)],
                        $"acceptance-post-expiry-business-failure-{attempt}"));
            Assert.Equal(
                attempt == 5 ? HttpStatusCode.Locked : HttpStatusCode.BadRequest,
                businessFailure.StatusCode);
        }

        ApiReply<JsonElement> outsiderAdminCall =
            await fixture.GetAsUserAsync<JsonElement>(
                user,
                "/api/admin/cards");
        Assert.Equal(HttpStatusCode.Forbidden, outsiderAdminCall.StatusCode);

        ApiReply<JsonElement> crossProviderEdit =
            await fixture.PutAsProviderAsync<JsonElement>(
                world.LaundryProvider,
                $"/api/provider/items/{world.MilkItem.Id}",
                new CatalogItemUpsertRequest(
                    CatalogItemType.Goods,
                    "Milk",
                    null,
                    null,
                    40m,
                    null,
                    null,
                    true));
        Assert.Contains(
            crossProviderEdit.StatusCode,
            new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });

        CreateRedemptionTokenResponse crossProviderQr = await fixture.CreateQrAsync(user);
        fixture.QrTokens.Add(crossProviderQr.Token);
        ApiReply<RedemptionResponse> foreignCashierAttempt =
            await fixture.PostAsCashierAsync<RedemptionResponse>(
                world.BarberCashier,
                "/api/provider/redemptions/confirm",
                new ConfirmRedemptionRequest(
                    crossProviderQr.Token,
                    [new RedemptionItemRequest(world.WashItem.Id, 1)],
                    "acceptance-foreign-cashier"));
        Assert.Equal(HttpStatusCode.Forbidden, foreignCashierAttempt.StatusCode);
        WalletSummaryResponse afterForeignCashier = await fixture.GetAsUserAsync<WalletSummaryResponse>(
            user,
            "/api/wallet/summary").RequireOkAsync();
        Assert.Equal(880m, afterForeignCashier.GoodsBalance);
        Assert.Equal(190m, afterForeignCashier.ServiceBalance);
        Assert.Equal(47m, Assert.Single(afterForeignCashier.ServiceUnits).Units);

        UserCardBalanceResponse goodsBalance = activeGroupCard.Balances
            .Single(balance => balance.Kind == CardPlanEntitlementKind.GoodsCredit);
        Assert.Equal(HttpStatusCode.OK, (
            await fixture.PostAsAdminAsync<UserCardBalanceResponse>(
                $"/api/admin/balances/{goodsBalance.Id}/adjust",
                new AdjustBalanceRequest(1m, "Acceptance audit adjustment"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (
            await fixture.PostAsAdminAsync<UserCardBalanceResponse>(
                $"/api/admin/balances/{goodsBalance.Id}/adjust",
                new AdjustBalanceRequest(-1m, "Acceptance adjustment reversal"))).StatusCode);

        IReadOnlyList<UserCardResponse> cardsBeforeExpiry =
            await fixture.GetAsUserAsync<IReadOnlyList<UserCardResponse>>(
                user,
                "/api/cards/my").RequireOkAsync();
        UserCardResponse cardBeforeExpiry = Assert.Single(
            cardsBeforeExpiry,
            card => card.Id == laundryCard.Id);
        Assert.Equal(UserCardStatus.Active, cardBeforeExpiry.Status);
        decimal cardBalanceBeforeExpiry = Assert.Single(cardBeforeExpiry.Balances).RemainingAmount;
        Assert.Equal(47m, cardBalanceBeforeExpiry);

        fixture.Clock.SetUtcNow(activatedLaundryCard.ExpiresAt!.Value.AddSeconds(1));
        CatalogItemResponse expensiveWash = await fixture.PutAsProviderAsync<CatalogItemResponse>(
            world.LaundryProvider,
            $"/api/provider/items/{world.WashItem.Id}",
            new CatalogItemUpsertRequest(
                CatalogItemType.Service,
                "Wash",
                null,
                null,
                200m,
                null,
                "WASH",
                true)).RequireOkAsync();
        Assert.Equal(200m, expensiveWash.Price);
        CreateRedemptionTokenResponse expiredCardQr = await fixture.CreateQrAsync(user);
        fixture.QrTokens.Add(expiredCardQr.Token);
        ApiReply<RedemptionResponse> expiredCardRedemption =
            await fixture.PostAsCashierAsync<RedemptionResponse>(
                world.LaundryCashier,
                "/api/provider/redemptions/confirm",
                new ConfirmRedemptionRequest(
                    expiredCardQr.Token,
                    [new RedemptionItemRequest(world.WashItem.Id, 1)],
                    "acceptance-expired-card-before-job"));
        Assert.Equal(HttpStatusCode.BadRequest, expiredCardRedemption.StatusCode);
        await fixture.PutAsProviderAsync<CatalogItemResponse>(
            world.LaundryProvider,
            $"/api/provider/items/{world.WashItem.Id}",
            new CatalogItemUpsertRequest(
                CatalogItemType.Service,
                "Wash",
                null,
                null,
                10m,
                null,
                "WASH",
                true)).RequireOkAsync();

        int expiredCardCount = await fixture.RunCardExpiryJobAsync();
        Assert.Equal(1, expiredCardCount);
        fixture.Clock.SetUtcNow(originalNow);

        UserCardResponse expiredCardResponse = Assert.Single(
            await fixture.GetAsUserAsync<IReadOnlyList<UserCardResponse>>(
                user,
                "/api/cards/my").RequireOkAsync(),
            card => card.Id == laundryCard.Id);
        Assert.Equal(UserCardStatus.Expired, expiredCardResponse.Status);
        Assert.Equal(cardBalanceBeforeExpiry, Assert.Single(expiredCardResponse.Balances).RemainingAmount);
        WalletSummaryResponse expiredUserSummary =
            await fixture.GetAsUserAsync<WalletSummaryResponse>(user, "/api/wallet/summary")
                .RequireOkAsync();
        Assert.Equal(880m, expiredUserSummary.GoodsBalance);
        Assert.Equal(190m, expiredUserSummary.ServiceBalance);
        Assert.Empty(expiredUserSummary.ServiceUnits);
        JsonElement expiryUserNotifications = (await fixture.GetAsUserAsync<JsonElement>(
            user,
            "/api/notifications")).RequireValue();
        Assert.Single(expiryUserNotifications.GetProperty("items").EnumerateArray(), notification =>
            notification.GetProperty("type").GetString() == "CardExpired");

        DateOnly today = MoneyGrowth.Api.Features.Settlements.CairoPeriodResolver.CairoDate(originalNow);
        SettlementResponse laundryDraft = await fixture.GenerateSettlementAsync(
            world.LaundryProviderId,
            today);
        Assert.Equal(30m, laundryDraft.TotalAmount);
        Assert.Equal(SettlementStatus.Draft, laundryDraft.Status);
        Assert.Equal(30m, laundryDraft.RedemptionLines.Sum(line => line.Amount));

        PagedResult<SettlementResponse> providerDraftList =
            await fixture.GetAsProviderAsync<PagedResult<SettlementResponse>>(
                world.LaundryProvider,
                "/api/provider/settlements").RequireOkAsync();
        Assert.DoesNotContain(providerDraftList.Items, settlement => settlement.Id == laundryDraft.Id);

        SettlementResponse supermarketDraft = await fixture.GenerateSettlementAsync(
            world.SupermarketProviderId,
            today);
        Assert.Equal(120m, supermarketDraft.TotalAmount);

        ApiReply<SettlementResponse> duplicateLaundrySettlement =
            await fixture.PostAsAdminAsync<SettlementResponse>(
                "/api/admin/settlements/generate",
                new GenerateSettlementRequest(world.LaundryProviderId, today, today));
        Assert.Equal(HttpStatusCode.Conflict, duplicateLaundrySettlement.StatusCode);

        SettlementResponse approved = await fixture.PostAsAdminAsync<SettlementResponse>(
            $"/api/admin/settlements/{laundryDraft.Id}/approve").RequireOkAsync();
        Assert.Equal(SettlementStatus.Approved, approved.Status);
        SettlementResponse paid = await fixture.PostAsAdminAsync<SettlementResponse>(
            $"/api/admin/settlements/{laundryDraft.Id}/pay",
            new PaySettlementRequest("acceptance-bank-reference")).RequireOkAsync();
        Assert.Equal(SettlementStatus.Paid, paid.Status);
        Assert.Equal(30m, paid.TotalAmount);

        PagedResult<SettlementResponse> providerPaidList =
            await fixture.GetAsProviderAsync<PagedResult<SettlementResponse>>(
                world.LaundryProvider,
                "/api/provider/settlements").RequireOkAsync();
        Assert.Equal(
            SettlementStatus.Paid,
            Assert.Single(providerPaidList.Items, item => item.Id == laundryDraft.Id).Status);

        ApiReply<SettlementResponse> paidDetailsBeforeReversal =
            await fixture.GetAsAdminAsync<SettlementResponse>(
                $"/api/admin/settlements/{laundryDraft.Id}");
        Assert.Equal(HttpStatusCode.OK, paidDetailsBeforeReversal.StatusCode);
        Assert.Equal(30m, paidDetailsBeforeReversal.RequireValue().TotalAmount);

        ReverseRedemptionResponse reversal = await fixture.PostAsAdminAsync<ReverseRedemptionResponse>(
            $"/api/admin/redemptions/{singleWashRedemption.Id}/reverse",
            new ReverseRedemptionRequest("Acceptance correction")).RequireOkAsync();
        Assert.Equal(RedemptionStatus.Reversed, reversal.Status);
        Assert.True(reversal.CreatesSettlementAdjustment);
        Assert.Equal(1m, Assert.Single(reversal.Allocations).AmountOrUnits);
        Assert.True(Assert.Single(reversal.Allocations).Restored);

        ApiReply<ReverseRedemptionResponse> duplicateReversal =
            await fixture.PostAsAdminAsync<ReverseRedemptionResponse>(
                $"/api/admin/redemptions/{singleWashRedemption.Id}/reverse",
                new ReverseRedemptionRequest("Duplicate reversal"));
        Assert.Equal(HttpStatusCode.Conflict, duplicateReversal.StatusCode);

        SettlementResponse paidUnchanged = await fixture.GetAsAdminAsync<SettlementResponse>(
            $"/api/admin/settlements/{laundryDraft.Id}").RequireOkAsync();
        Assert.Equal(SettlementStatus.Paid, paidUnchanged.Status);
        Assert.Equal(30m, paidUnchanged.TotalAmount);
        Assert.Equal(30m, paidUnchanged.RedemptionLines.Sum(line => line.Amount));

        SettlementResponse adjustmentSettlement = await fixture.GenerateSettlementAsync(
            world.LaundryProviderId,
            today.AddDays(1));
        Assert.Equal(-10m, adjustmentSettlement.TotalAmount);
        SettlementLineResponse adjustment = Assert.Single(adjustmentSettlement.ReversalAdjustments);
        Assert.Equal(SettlementLineKind.ReversalAdjustment, adjustment.Kind);
        Assert.Equal(singleWashRedemption.Id, adjustment.RedemptionId);
        Assert.Equal(-10m, adjustment.Amount);

        SettlementResponse followingLaundrySettlement = await fixture.GenerateSettlementAsync(
            world.LaundryProviderId,
            today.AddDays(2));
        Assert.Equal(0m, followingLaundrySettlement.TotalAmount);
        Assert.Empty(followingLaundrySettlement.ReversalAdjustments);

        PagedResult<LedgerEntryResponse> reversedLedger =
            await fixture.GetAsUserAsync<PagedResult<LedgerEntryResponse>>(
                user,
                $"/api/wallet/transactions?cardId={laundryCard.Id}").RequireOkAsync();
        LedgerEntryResponse refundEntry = Assert.Single(
            reversedLedger.Items,
            entry =>
                entry.Type == LedgerEntryType.Refund &&
                entry.ReferenceId == singleWashRedemption.Id);
        Assert.Equal(1m, refundEntry.Amount);
        Assert.Equal(48m, refundEntry.BalanceAfter);

        string dateFilter = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        AdminDashboardResponse dashboard = await fixture.GetAsAdminAsync<AdminDashboardResponse>(
            $"/api/admin/dashboard?from={dateFilter}&to={dateFilter}").RequireOkAsync();
        Assert.Equal(1300m, dashboard.Revenue);
        Assert.Equal(200m, dashboard.TotalRedeemedValue);

        PagedResult<BalanceReportRow> balancesReport =
            await fixture.GetAsAdminAsync<PagedResult<BalanceReportRow>>(
                $"/api/admin/reports/balances?from={dateFilter}&to={dateFilter}").RequireOkAsync();
        foreach (CardPlanEntitlementKind kind in Enum.GetValues<CardPlanEntitlementKind>())
        {
            decimal dashboardLiability = dashboard.OutstandingLiability
                .Where(item => item.Kind == kind)
                .Sum(item => item.RemainingAmount);
            decimal reportLiability = balancesReport.Items
                .Where(item => item.Kind == kind)
                .Sum(item => item.RemainingAmount);
            Assert.Equal(dashboardLiability, reportLiability);
        }

        Assert.Equal(
            new[] { 880m, 190m, 0m },
            Enum.GetValues<CardPlanEntitlementKind>()
                .Select(kind => dashboard.OutstandingLiability
                    .Where(item => item.Kind == kind)
                    .Sum(item => item.RemainingAmount))
                .OrderByDescending(value => value));

        PagedResult<ExpiringCardReportRow> expiringReport =
            await fixture.GetAsAdminAsync<PagedResult<ExpiringCardReportRow>>(
                "/api/admin/reports/expiring-cards").RequireOkAsync();
        Assert.Equal(dashboard.CardsExpiringInNext30Days, expiringReport.TotalCount);

        PagedResult<SalesReportRow> salesReport =
            await fixture.GetAsAdminAsync<PagedResult<SalesReportRow>>(
                $"/api/admin/reports/sales?from={dateFilter}&to={dateFilter}").RequireOkAsync();
        Assert.Contains(salesReport.Items, row =>
            row.CategoryId == world.LaundryCategory.Id &&
            row.CategoryName == world.LaundryCategory.Name);

        PagedResult<RedemptionReportRow> redemptionReport =
            await fixture.GetAsAdminAsync<PagedResult<RedemptionReportRow>>(
                $"/api/admin/reports/redemptions?from={dateFilter}&to={dateFilter}").RequireOkAsync();
        Assert.Contains(redemptionReport.Items, row =>
            row.CategoryId == world.LaundryCategory.Id &&
            row.CategoryName == world.LaundryCategory.Name);
        Assert.Contains(redemptionReport.Items, row =>
            row.CategoryId == world.SupermarketCategory.Id &&
            row.CategoryName == world.SupermarketCategory.Name);
        Assert.Contains(redemptionReport.Items, row =>
            row.CategoryId == world.BarberCategory.Id &&
            row.CategoryName == world.BarberCategory.Name);
        Assert.DoesNotContain(redemptionReport.Items, row =>
            row.RedemptionCount > 0 && row.Status == RedemptionStatus.Reversed);

        PagedResult<BalanceReportRow> allBalances =
            await fixture.GetAsAdminAsync<PagedResult<BalanceReportRow>>(
                "/api/admin/reports/balances?pageSize=100").RequireOkAsync();
        Assert.NotEmpty(allBalances.Items);
        foreach ((string filter, Func<BalanceReportRow, bool> matches) in
            new (string, Func<BalanceReportRow, bool>)[]
            {
                ("kind=GoodsCredit", row => row.Kind == CardPlanEntitlementKind.GoodsCredit),
                ("kind=ServiceUnits", row => row.Kind == CardPlanEntitlementKind.ServiceUnits),
                ($"categoryId={world.LaundryCategory.Id}", row => row.CategoryId == world.LaundryCategory.Id),
                ("minAmount=190", row => row.RemainingAmount >= 190m),
                ($"kind=GoodsCredit&minAmount=190&from={dateFilter}&to={dateFilter}",
                    row => row.Kind == CardPlanEntitlementKind.GoodsCredit && row.RemainingAmount >= 190m)
            })
        {
            PagedResult<BalanceReportRow> filteredBalances =
                await fixture.GetAsAdminAsync<PagedResult<BalanceReportRow>>(
                    $"/api/admin/reports/balances?pageSize=100&{filter}").RequireOkAsync();
            Assert.Equal(allBalances.Items.Where(matches), filteredBalances.Items);
        }

        string summaryEnd = today.AddDays(2).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        PagedResult<SettlementSummaryReportRow> settlementSummary =
            await fixture.GetAsAdminAsync<PagedResult<SettlementSummaryReportRow>>(
                $"/api/admin/reports/settlements-summary?from={dateFilter}&to={summaryEnd}").RequireOkAsync();
        Assert.Equal(
            new[]
            {
                (world.LaundryProviderId, SettlementStatus.Draft, 2, -10m, -10m),
                (world.LaundryProviderId, SettlementStatus.Paid, 1, 30m, 0m),
                (world.SupermarketProviderId, SettlementStatus.Draft, 1, 120m, 120m)
            },
            settlementSummary.Items.Select(row => (
                row.ProviderId,
                row.Status,
                row.SettlementCount,
                row.TotalAmount,
                row.UnpaidAmountOwed)));

        foreach (string report in new[]
        {
            "sales", "redemptions", "balances", "expiring-cards", "settlements-summary"
        })
        {
            ApiReply<JsonElement> csv = await fixture.GetAsAdminAsync<JsonElement>(
                $"/api/admin/reports/{report}?format=csv&from={dateFilter}&to={summaryEnd}");
            Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        }

        IReadOnlyList<CategoryResponse> publicCategories =
            await fixture.GetAsUserAsync<IReadOnlyList<CategoryResponse>>(
                user,
                "/api/categories").RequireOkAsync();
        Assert.Contains(publicCategories, category => category.Id == world.LaundryCategory.Id);
        Assert.Contains(publicCategories, category => category.Id == world.SupermarketCategory.Id);
        Assert.Contains(publicCategories, category => category.Id == world.BarberCategory.Id);

        using ApiActor disabledUser = await fixture.RegisterUserAsync("Disabled after token issue");
        ApiReply<JsonElement> disable = await fixture.PostAsAdminAsync<JsonElement>(
            $"/api/admin/users/{disabledUser.UserId}/disable",
            new DisableUserRequest("Acceptance security check"));
        Assert.Equal(HttpStatusCode.NoContent, disable.StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await fixture.GetAsUserAsync<JsonElement>(disabledUser, "/api/auth/me")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await fixture.PostAnonymousAsync<JsonElement>(
                "/api/auth/refresh",
                new RefreshRequest(disabledUser.Tokens.RefreshToken))).StatusCode);

        using ApiActor unrelatedUser = await fixture.RegisterUserAsync("Unrelated user");
        ApiReply<JsonElement> userNotifications =
            await fixture.GetAsUserAsync<JsonElement>(user, "/api/notifications");
        Assert.Equal(HttpStatusCode.OK, userNotifications.StatusCode);
        JsonElement notificationItems = userNotifications.RequireValue()
            .GetProperty("items");
        Assert.Contains(notificationItems.EnumerateArray(), notification =>
            notification.GetProperty("type").GetString() == "CardActivated");
        Assert.Contains(notificationItems.EnumerateArray(), notification =>
            notification.GetProperty("type").GetString() == "RedemptionCompleted");
        Assert.Contains(notificationItems.EnumerateArray(), notification =>
            notification.GetProperty("type").GetString() == "RedemptionReversed");
        Assert.Contains(notificationItems.EnumerateArray(), notification =>
            notification.GetProperty("type").GetString() == "CardExpired");
        foreach (JsonElement notification in notificationItems.EnumerateArray())
        {
            string body = notification.GetProperty("body").GetString() ?? string.Empty;
            string bodyAr = notification.GetProperty("bodyAr").GetString() ?? string.Empty;
            string data = notification.GetProperty("dataJson").GetString() ?? string.Empty;
            Assert.DoesNotContain("secret", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("secret", bodyAr, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("secret", data, StringComparison.OrdinalIgnoreCase);
            Assert.All(fixture.QrTokens, token =>
            {
                Assert.DoesNotContain(token, body, StringComparison.Ordinal);
                Assert.DoesNotContain(token, bodyAr, StringComparison.Ordinal);
                Assert.DoesNotContain(token, data, StringComparison.Ordinal);
            });
        }

        JsonElement unrelatedNotifications =
            (await fixture.GetAsUserAsync<JsonElement>(
                unrelatedUser,
                "/api/notifications")).RequireValue();
        Assert.Empty(unrelatedNotifications.GetProperty("items").EnumerateArray());

        ApiReply<JsonElement> auditLogs =
            await fixture.GetAsAdminAsync<JsonElement>("/api/admin/audit-logs?page=1&pageSize=100");
        Assert.Equal(HttpStatusCode.OK, auditLogs.StatusCode);
        JsonElement auditItems = auditLogs.RequireValue().GetProperty("items");
        foreach (string action in new[]
        {
            "CardActivated",
            "BalanceAdjusted",
            "SettlementGenerated",
            "SettlementApproved",
            "SettlementPaid",
            "RedemptionReversed"
        })
        {
            Assert.Contains(auditItems.EnumerateArray(), entry =>
                entry.GetProperty("action").GetString() == action);
        }
        foreach (HttpMethod method in new[]
        {
            HttpMethod.Post,
            HttpMethod.Put,
            HttpMethod.Patch,
            HttpMethod.Delete
        })
        {
            Assert.Equal(
                HttpStatusCode.MethodNotAllowed,
                (await fixture.SendAsAsync<JsonElement>(
                    world.Admin,
                    method,
                    "/api/admin/audit-logs")).StatusCode);
        }
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private sealed class ScenarioFixture : IAsyncDisposable
    {
        private readonly WebApplicationFactory<Program> _factory;
        private readonly HttpClient _anonymousClient;
        private ApiActor? _adminActor;

        private ScenarioFixture(
            WebApplicationFactory<Program> factory,
            MutableTimeProvider clock)
        {
            _factory = factory;
            Clock = clock;
            _anonymousClient = factory.CreateClient();
        }

        public MutableTimeProvider Clock { get; }
        public ScenarioWorld World { get; private set; } = null!;
        public List<string> QrTokens { get; } = [];

        public static async Task<ScenarioFixture> CreateAsync(
            WebApplicationFactory<Program> factory,
            MutableTimeProvider clock)
        {
            var fixture = new ScenarioFixture(factory, clock);
            fixture.World = await fixture.BuildWorldAsync();
            return fixture;
        }

        public async ValueTask DisposeAsync()
        {
            foreach (ApiActor actor in new[]
            {
                World.Admin,
                World.User,
                World.LaundryProvider,
                World.SupermarketProvider,
                World.BarberProvider,
                World.LaundryCashier,
                World.SupermarketCashier,
                World.BarberCashier
            })
            {
                actor.Dispose();
            }

            _anonymousClient.Dispose();
            await _factory.DisposeAsync();
        }

        public Task<ApiReply<T>> GetAsAdminAsync<T>(string path)
            => SendAsAsync<T>(_adminActor ?? World.Admin, HttpMethod.Get, path);

        public Task<ApiReply<T>> PostAsAdminAsync<T>(string path, object? payload = null)
            => SendAsAsync<T>(_adminActor ?? World.Admin, HttpMethod.Post, path, payload);

        public Task<ApiReply<T>> DeleteAsAdminAsync<T>(string path)
            => SendAsAsync<T>(_adminActor ?? World.Admin, HttpMethod.Delete, path);

        public Task<ApiReply<T>> GetAsProviderAsync<T>(ApiActor provider, string path)
            => SendAsAsync<T>(provider, HttpMethod.Get, path);

        public Task<ApiReply<T>> PostAsProviderAsync<T>(
            ApiActor provider,
            string path,
            object? payload = null)
            => SendAsAsync<T>(provider, HttpMethod.Post, path, payload);

        public Task<ApiReply<T>> PutAsProviderAsync<T>(
            ApiActor provider,
            string path,
            object? payload)
            => SendAsAsync<T>(provider, HttpMethod.Put, path, payload);

        public Task<ApiReply<T>> PostAsCashierAsync<T>(
            ApiActor cashier,
            string path,
            object? payload = null)
            => SendAsAsync<T>(cashier, HttpMethod.Post, path, payload);

        public Task<ApiReply<T>> GetAsUserAsync<T>(ApiActor user, string path)
            => SendAsAsync<T>(user, HttpMethod.Get, path);

        public Task<ApiReply<T>> PostAsUserAsync<T>(
            ApiActor user,
            string path,
            object? payload = null)
            => SendAsAsync<T>(user, HttpMethod.Post, path, payload);

        public Task<ApiReply<T>> PostAnonymousAsync<T>(string path, object? payload = null)
            => SendAsync<T>(_anonymousClient, HttpMethod.Post, path, payload);

        public Task<ApiReply<T>> SendAsAsync<T>(
            ApiActor actor,
            HttpMethod method,
            string path,
            object? payload = null)
            => SendAsync<T>(actor.Client, method, path, payload);

        public async Task<CreateRedemptionTokenResponse> CreateQrAsync(ApiActor user)
            => await (await PostAsUserAsync<CreateRedemptionTokenResponse>(
                user,
                "/api/redemptions/qr")).RequireCreatedAsync();

        public async Task<RedemptionResponse> ConfirmAsync(
            ApiActor cashier,
            string token,
            Guid itemId,
            int quantity,
            string key)
        {
            return await PostAsCashierAsync<RedemptionResponse>(
                cashier,
                "/api/provider/redemptions/confirm",
                new ConfirmRedemptionRequest(
                    token,
                    [new RedemptionItemRequest(itemId, quantity)],
                    key)).RequireOkAsync();
        }

        public async Task<SettlementResponse> GenerateSettlementAsync(
            Guid providerId,
            DateOnly date)
        {
            return await PostAsAdminAsync<SettlementResponse>(
                "/api/admin/settlements/generate",
                new GenerateSettlementRequest(providerId, date, date)).RequireCreatedAsync();
        }

        public async Task<int> RunCardExpiryJobAsync()
        {
            CardExpiryJob job = _factory.Services.GetRequiredService<CardExpiryJob>();
            return await job.ProcessBatchAsync();
        }

        private async Task<ScenarioWorld> BuildWorldAsync()
        {
            await CreateAdminAsync();
            ApiActor admin = await LoginActorAsync(
                "acceptance-admin@example.test",
                InitialPassword);
            _adminActor = admin;

            CategoryResponse laundry = await PostAsAdminAsync<CategoryResponse>(
                "/api/admin/categories",
                new CategoryUpsertRequest("Laundry", "Laundry", null, 1, true))
                .RequireCreatedAsync();
            CategoryResponse supermarket = await PostAsAdminAsync<CategoryResponse>(
                "/api/admin/categories",
                new CategoryUpsertRequest("Supermarket", "Supermarket", null, 2, true))
                .RequireCreatedAsync();
            CategoryResponse barber = await PostAsAdminAsync<CategoryResponse>(
                "/api/admin/categories",
                new CategoryUpsertRequest("Barber", "Barber", null, 3, true))
                .RequireCreatedAsync();

            ProviderCreation laundryProvider = await CreateProviderAsync(laundry, "Laundry Provider");
            ProviderCreation supermarketProvider =
                await CreateProviderAsync(supermarket, "Supermarket Provider");
            ProviderCreation barberProvider = await CreateProviderAsync(barber, "Barber Provider");

            BranchResponse laundryBranch = await PostAsAdminAsync<BranchResponse>(
                $"/api/admin/providers/{laundryProvider.Provider.Id}/branches",
                new CreateBranchRequest("Laundry Branch", "Cairo", 30.0444m, 31.2357m, true))
                .RequireCreatedAsync();
            BranchResponse supermarketBranch = await PostAsAdminAsync<BranchResponse>(
                $"/api/admin/providers/{supermarketProvider.Provider.Id}/branches",
                new CreateBranchRequest("Supermarket Branch", "Cairo", 30.0444m, 31.2357m, true))
                .RequireCreatedAsync();
            BranchResponse barberBranch = await PostAsAdminAsync<BranchResponse>(
                $"/api/admin/providers/{barberProvider.Provider.Id}/branches",
                new CreateBranchRequest("Barber Branch", "Cairo", 30.0444m, 31.2357m, true))
                .RequireCreatedAsync();

            ApiActor laundryCashier = await CreateCashierAsync(laundryBranch);
            ApiActor supermarketCashier = await CreateCashierAsync(supermarketBranch);
            ApiActor barberCashier = await CreateCashierAsync(barberBranch);

            ApiActor laundryOwner = await CompleteProviderPasswordChangeAsync(
                laundryProvider,
                assertPasswordGate: true);
            ApiActor supermarketOwner = await CompleteProviderPasswordChangeAsync(
                supermarketProvider,
                assertPasswordGate: false);
            ApiActor barberOwner = await CompleteProviderPasswordChangeAsync(
                barberProvider,
                assertPasswordGate: false);

            CatalogItemResponse wash = await PostAsProviderAsync<CatalogItemResponse>(
                laundryOwner,
                "/api/provider/items",
                new CatalogItemUpsertRequest(
                    CatalogItemType.Service,
                    "Wash",
                    null,
                    null,
                    10m,
                    null,
                    "WASH",
                    true)).RequireCreatedAsync();
            Assert.Equal("Wash", wash.Name);
            Assert.Equal(CatalogItemType.Service, wash.Type);
            Assert.Equal("WASH", wash.ServiceCode);
            Assert.Equal(10m, wash.Price);
            CatalogItemResponse milk = await PostAsProviderAsync<CatalogItemResponse>(
                supermarketOwner,
                "/api/provider/items",
                new CatalogItemUpsertRequest(
                    CatalogItemType.Goods,
                    "Milk",
                    null,
                    null,
                    40m,
                    null,
                    null,
                    true)).RequireCreatedAsync();
            Assert.Equal("Milk", milk.Name);
            Assert.Equal(CatalogItemType.Goods, milk.Type);
            Assert.Equal(40m, milk.Price);
            CatalogItemResponse haircut = await PostAsProviderAsync<CatalogItemResponse>(
                barberOwner,
                "/api/provider/items",
                new CatalogItemUpsertRequest(
                    CatalogItemType.Service,
                    "Haircut",
                    null,
                    null,
                    60m,
                    null,
                    "HAIRCUT",
                    true)).RequireCreatedAsync();
            Assert.Equal("Haircut", haircut.Name);
            Assert.Equal(CatalogItemType.Service, haircut.Type);
            Assert.Equal("HAIRCUT", haircut.ServiceCode);
            Assert.Equal(60m, haircut.Price);

            CatalogItemResponse adminManagedProbe = await PostAsProviderAsync<CatalogItemResponse>(
                laundryOwner,
                "/api/provider/items",
                new CatalogItemUpsertRequest(
                    CatalogItemType.Goods,
                    "Admin item management probe",
                    null,
                    null,
                    1m,
                    null,
                    null,
                    true)).RequireCreatedAsync();
            IReadOnlyList<CatalogItemResponse> visibleAdminItems =
                await GetAsAdminAsync<IReadOnlyList<CatalogItemResponse>>(
                    $"/api/admin/items?providerId={laundryProvider.Provider.Id}").RequireOkAsync();
            Assert.Contains(visibleAdminItems, item => item.Id == adminManagedProbe.Id);
            Assert.Equal(HttpStatusCode.NoContent, (
                await DeleteAsAdminAsync<JsonElement>(
                    $"/api/admin/items/{adminManagedProbe.Id}")).StatusCode);
            IReadOnlyList<CatalogItemResponse> afterAdminDeactivation =
                await GetAsAdminAsync<IReadOnlyList<CatalogItemResponse>>(
                    $"/api/admin/items?providerId={laundryProvider.Provider.Id}").RequireOkAsync();
            Assert.False(Assert.Single(
                afterAdminDeactivation,
                item => item.Id == adminManagedProbe.Id).IsActive);

            CardPlanGroupResponse laundryGroup = await PostAsAdminAsync<CardPlanGroupResponse>(
                "/api/admin/card-plan-groups",
                new CardPlanGroupUpsertRequest(
                    CardPlanGroupType.Category,
                    laundry.Id,
                    "Laundry Plans",
                    "Laundry Plans",
                    null,
                    null,
                    true,
                    1)).RequireCreatedAsync();
            CardPlanResponse plan300 = await CreatePlanAsync(
                laundryGroup.Id,
                "Laundry 300",
                300m,
                30,
                [new CardPlanEntitlementRequest(
                    CardPlanEntitlementKind.ServiceUnits,
                    50m,
                    laundry.Id,
                    "WASH")]);
            Assert.Equal(300m, plan300.Price);
            Assert.Equal(30, plan300.ValidityDays);
            Assert.Equal(50m, Assert.Single(plan300.Entitlements).Amount);
            CardPlanResponse plan400 = await CreatePlanAsync(
                laundryGroup.Id,
                "Laundry 400",
                400m,
                60,
                [new CardPlanEntitlementRequest(
                    CardPlanEntitlementKind.ServiceUnits,
                    80m,
                    laundry.Id,
                    "WASH")]);
            Assert.Equal(400m, plan400.Price);
            Assert.Equal(60, plan400.ValidityDays);
            Assert.Equal(80m, Assert.Single(plan400.Entitlements).Amount);

            CardPlanGroupResponse generalGroup = await PostAsAdminAsync<CardPlanGroupResponse>(
                "/api/admin/card-plan-groups",
                new CardPlanGroupUpsertRequest(
                    CardPlanGroupType.Group,
                    null,
                    "Al-Mostafa",
                    "Al-Mostafa",
                    null,
                    null,
                    true,
                    2)).RequireCreatedAsync();
            CardPlanResponse generalPlan = await CreatePlanAsync(
                generalGroup.Id,
                "Al-Mostafa 1000",
                1000m,
                365,
                [
                    new CardPlanEntitlementRequest(
                        CardPlanEntitlementKind.GoodsCredit,
                        1000m,
                        null,
                        null),
                    new CardPlanEntitlementRequest(
                        CardPlanEntitlementKind.ServiceCredit,
                        250m,
                        null,
                        null)
                ]);
            Assert.Equal(1000m, generalPlan.Price);
            Assert.Equal(1000m, generalPlan.Entitlements
                .Single(entitlement => entitlement.Kind == CardPlanEntitlementKind.GoodsCredit).Amount);
            Assert.Equal(250m, generalPlan.Entitlements
                .Single(entitlement => entitlement.Kind == CardPlanEntitlementKind.ServiceCredit).Amount);
            Assert.All(generalPlan.Entitlements, entitlement => Assert.Null(entitlement.CategoryId));

            ApiActor user = await RegisterUserAsync("Acceptance customer");
            return new ScenarioWorld(
                admin,
                user,
                laundry,
                supermarket,
                barber,
                laundryProvider.Provider.Id,
                supermarketProvider.Provider.Id,
                laundryOwner,
                supermarketOwner,
                barberOwner,
                laundryCashier,
                supermarketCashier,
                barberCashier,
                wash,
                milk,
                haircut,
                plan300,
                generalPlan);
        }

        private async Task CreateAdminAsync()
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            UserManager<AppUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var admin = new AppUser
            {
                Email = "acceptance-admin@example.test",
                UserName = "acceptance-admin@example.test",
                DisplayName = "Acceptance admin",
                EmailConfirmed = true
            };
            IdentityResult created = await users.CreateAsync(admin, InitialPassword);
            Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Description)));
            IdentityResult roleAdded = await users.AddToRoleAsync(admin, Roles.Admin);
            Assert.True(roleAdded.Succeeded, string.Join("; ", roleAdded.Errors.Select(error => error.Description)));
        }

        private async Task<ProviderCreation> CreateProviderAsync(CategoryResponse category, string name)
        {
            string ownerEmail = $"owner-{Guid.NewGuid():N}@example.test";
            ProviderResponse provider = await PostAsAdminAsync<ProviderResponse>(
                "/api/admin/providers",
                new CreateProviderRequest(
                    category.Id,
                    name,
                    null,
                    ownerEmail,
                    true)).RequireCreatedAsync();
            Assert.False(string.IsNullOrWhiteSpace(provider.OwnerTemporaryPassword));
            return new ProviderCreation(provider, ownerEmail, provider.OwnerTemporaryPassword!);
        }

        private async Task<ApiActor> CompleteProviderPasswordChangeAsync(
            ProviderCreation provider,
            bool assertPasswordGate)
        {
            using ApiActor temporaryOwner = await LoginActorAsync(
                provider.OwnerEmail,
                provider.TemporaryPassword);

            if (assertPasswordGate)
            {
                await AssertMustChangePasswordGateAsync(temporaryOwner);
            }

            AuthResponse changed = await PostAsUserAsync<AuthResponse>(
                temporaryOwner,
                "/api/auth/change-password",
                new ChangePasswordRequest(provider.TemporaryPassword, ChangedPassword))
                .RequireOkAsync();
            AuthResponse refreshed = await PostAnonymousAsync<AuthResponse>(
                "/api/auth/refresh",
                new RefreshRequest(changed.RefreshToken)).RequireOkAsync();
            ApiActor refreshedOwner = CreateActor(refreshed);

            Assert.Equal(HttpStatusCode.NoContent, (
                await PostAnonymousAsync<JsonElement>(
                    "/api/auth/logout",
                    new LogoutRequest(refreshed.RefreshToken))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (
                await GetAsUserAsync<UserResponse>(refreshedOwner, "/api/auth/me")).StatusCode);
            return refreshedOwner;
        }

        private async Task AssertMustChangePasswordGateAsync(ApiActor actor)
        {
            RouteEndpoint[] endpoints = _factory.Services
                .GetRequiredService<EndpointDataSource>()
                .Endpoints
                .OfType<RouteEndpoint>()
                .Where(endpoint =>
                    endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null &&
                    endpoint.Metadata.GetMetadata<HttpMethodMetadata>() is not null &&
                    endpoint.RoutePattern.RawText is { } route &&
                    route.StartsWith("/api", StringComparison.Ordinal))
                .ToArray();

            int blockedRouteCount = 0;
            foreach (RouteEndpoint endpoint in endpoints)
            {
                string rawPath = endpoint.RoutePattern.RawText!;
                if (IsAllowedPasswordChangeRoute(rawPath))
                {
                    continue;
                }

                HttpMethod[] methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!
                    .HttpMethods
                    .Where(method => method != HttpMethods.Head)
                    .Select(method => new HttpMethod(method))
                    .ToArray();
                foreach (HttpMethod method in methods)
                {
                    string path = Regex.Replace(
                        rawPath,
                        @"\{[^}]+\}",
                        match => match.Value.Contains(":guid", StringComparison.Ordinal)
                            ? Guid.Empty.ToString()
                            : "acceptance");
                    ApiReply<JsonElement> blocked =
                        await SendAsAsync<JsonElement>(actor, method, path);
                    Assert.Equal(
                        HttpStatusCode.Forbidden,
                        blocked.StatusCode);
                    Assert.Contains(
                        "PasswordChangeRequired",
                        blocked.Body,
                        StringComparison.Ordinal);
                    blockedRouteCount++;
                }
            }

            Assert.True(blockedRouteCount > 0);
            Assert.Equal(HttpStatusCode.OK, (
                await GetAsUserAsync<UserResponse>(actor, "/api/auth/me")).StatusCode);
        }

        private static bool IsAllowedPasswordChangeRoute(string route)
            => route.Equals("/api/auth/me", StringComparison.OrdinalIgnoreCase) ||
                route.Equals("/api/auth/change-password", StringComparison.OrdinalIgnoreCase) ||
                route.Equals("/api/auth/logout", StringComparison.OrdinalIgnoreCase) ||
                route.Equals("/api/auth/refresh", StringComparison.OrdinalIgnoreCase);

        private async Task<ApiActor> CreateCashierAsync(BranchResponse branch)
        {
            using ApiActor registered = await RegisterUserAsync($"Cashier {branch.Name}");
            _ = await PostAsAdminAsync<StaffMemberResponse>(
                "/api/admin/staff",
                new AssignStaffRequest(registered.UserId, branch.Id, StaffRole.Cashier))
                .RequireCreatedAsync();
            return await LoginActorAsync(registered.Email, InitialPassword);
        }

        public async Task<ApiActor> RegisterUserAsync(string displayName)
        {
            string email = $"acceptance-{Guid.NewGuid():N}@example.test";
            AuthResponse tokens = await SendAsync<AuthResponse>(
                _anonymousClient,
                HttpMethod.Post,
                "/api/auth/register",
                new RegisterRequest(email, InitialPassword, displayName)).RequireCreatedAsync();
            ApiActor actor = CreateActor(tokens, email);
            UserResponse profile = await GetAsUserAsync<UserResponse>(actor, "/api/auth/me")
                .RequireOkAsync();
            actor.UserId = profile.Id;
            return actor;
        }

        private async Task<ApiActor> LoginActorAsync(string email, string password)
        {
            AuthResponse tokens = await PostAnonymousAsync<AuthResponse>(
                "/api/auth/login",
                new LoginRequest(email, password)).RequireOkAsync();
            ApiActor actor = CreateActor(tokens, email);
            UserResponse profile = await GetAsUserAsync<UserResponse>(actor, "/api/auth/me")
                .RequireOkAsync();
            actor.UserId = profile.Id;
            return actor;
        }

        private ApiActor CreateActor(AuthResponse tokens, string? email = null)
        {
            HttpClient client = _factory.CreateClient();
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
            return new ApiActor(client, tokens, email ?? string.Empty);
        }

        private async Task<CardPlanResponse> CreatePlanAsync(
            Guid groupId,
            string name,
            decimal price,
            int validityDays,
            IReadOnlyList<CardPlanEntitlementRequest> entitlements)
            => await PostAsAdminAsync<CardPlanResponse>(
                "/api/admin/card-plans",
                new CreateCardPlanRequest(
                    groupId,
                    name,
                    price,
                    validityDays,
                    true,
                    1,
                    entitlements)).RequireCreatedAsync();

        private async Task<ApiReply<T>> SendAsync<T>(
            HttpClient client,
            HttpMethod method,
            string path,
            object? payload = null)
        {
            using var request = new HttpRequestMessage(method, path);
            if (payload is not null)
            {
                request.Content = JsonContent.Create(payload, options: JsonOptions);
            }

            using HttpResponseMessage response = await client.SendAsync(request);
            string body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("commission", body, StringComparison.OrdinalIgnoreCase);
            T? content = default;
            if (!string.IsNullOrWhiteSpace(body) &&
                response.Content.Headers.ContentType?.MediaType?.Contains(
                    "json",
                    StringComparison.OrdinalIgnoreCase) == true)
            {
                content = JsonSerializer.Deserialize<T>(body, JsonOptions);
            }

            return new ApiReply<T>(response.StatusCode, content, body);
        }
    }

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void SetUtcNow(DateTimeOffset utcNow) => _utcNow = utcNow;
    }

    private sealed record ScenarioWorld(
        ApiActor Admin,
        ApiActor User,
        CategoryResponse LaundryCategory,
        CategoryResponse SupermarketCategory,
        CategoryResponse BarberCategory,
        Guid LaundryProviderId,
        Guid SupermarketProviderId,
        ApiActor LaundryProvider,
        ApiActor SupermarketProvider,
        ApiActor BarberProvider,
        ApiActor LaundryCashier,
        ApiActor SupermarketCashier,
        ApiActor BarberCashier,
        CatalogItemResponse WashItem,
        CatalogItemResponse MilkItem,
        CatalogItemResponse HaircutItem,
        CardPlanResponse LaundryPlan300,
        CardPlanResponse GeneralPlan1000);

    private sealed record ProviderCreation(
        ProviderResponse Provider,
        string OwnerEmail,
        string TemporaryPassword);

    private sealed class ApiActor(HttpClient client, AuthResponse tokens, string email) : IDisposable
    {
        public HttpClient Client { get; } = client;
        public AuthResponse Tokens { get; } = tokens;
        public string Email { get; } = email;
        public Guid UserId { get; set; }

        public void Dispose() => Client.Dispose();
    }

    internal sealed record ApiReply<T>(HttpStatusCode StatusCode, T? Value, string Body)
    {
        public T RequireValue()
        {
            Assert.True(Value is not null, $"Expected a JSON response body. Actual body: {Body}");
            return Value!;
        }

        public Task<T> RequireOkAsync()
        {
            Assert.True(
                StatusCode == HttpStatusCode.OK,
                $"Expected 200 OK, got {(int)StatusCode} {StatusCode}. Body: {Body}");
            return Task.FromResult(RequireValue());
        }

        public Task<T> RequireCreatedAsync()
        {
            Assert.True(
                StatusCode == HttpStatusCode.Created,
                $"Expected 201 Created, got {(int)StatusCode} {StatusCode}. Body: {Body}");
            return Task.FromResult(RequireValue());
        }
    }

}

internal static class WholeSystemAcceptanceReplyExtensions
{
    internal static async Task<T> RequireOkAsync<T>(
        this Task<WholeSystemAcceptanceTests.ApiReply<T>> responseTask)
        => await (await responseTask).RequireOkAsync();

    internal static async Task<T> RequireCreatedAsync<T>(
        this Task<WholeSystemAcceptanceTests.ApiReply<T>> responseTask)
        => await (await responseTask).RequireCreatedAsync();
}
