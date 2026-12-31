using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.Cards;
using MoneyGrowth.Api.Features.Redemptions;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class RedemptionEndpointsTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    [Fact]
    public async Task ExpiredToken_IsRejectedWithoutCountingFailedAttempt()
    {
        using RedemptionFixture fixture = await CreateFixtureAsync();
        CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            RedemptionToken entity = await db.RedemptionTokens.SingleAsync(item => item.Id == token.TokenId);
            entity.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
        }

        HttpResponseMessage response = await fixture.CashierClient.PostAsJsonAsync(
            "/api/provider/redemptions/scan",
            new RedemptionTokenRequest(token.Token));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await GetFailedAttemptsAsync(token.TokenId));
    }

    [Theory]
    [InlineData(UserCardStatus.Active)] // Past its expiry, but the expiry job has not run yet.
    [InlineData(UserCardStatus.Expired)]
    public async Task CreateQr_WhenEveryCardIsExpired_ReturnsCardExpired(UserCardStatus secondCardStatus)
    {
        DateTimeOffset expired = DateTimeOffset.UtcNow.AddMinutes(-1);
        using RedemptionFixture fixture = await CreateFixtureAsync(expiresAt: expired);
        await AddCardAsync(fixture.CustomerId, secondCardStatus, expired);

        await AssertQrRejectedAsync(fixture.UserClient, "CardExpired");
    }

    [Fact]
    public async Task CreateQr_WithoutAnyCard_ReturnsActiveCardRequired()
    {
        using HttpClient client = await CreateUserClientAsync(Roles.User);

        await AssertQrRejectedAsync(client, "ActiveCardRequired");
    }

    [Theory]
    [InlineData(UserCardStatus.PendingPayment, false)]
    [InlineData(UserCardStatus.Cancelled, false)]
    [InlineData(UserCardStatus.PendingPayment, true)] // Not all of the cards are expired.
    public async Task CreateQr_WhenACardIsNeitherActiveNorExpired_ReturnsActiveCardRequired(
        UserCardStatus status,
        bool alsoHasExpiredCard)
    {
        using HttpClient client = await CreateUserClientAsync(Roles.User);
        await AddCardAsync(GetUserId(client), status, expiresAt: null);
        if (alsoHasExpiredCard)
        {
            await AddCardAsync(GetUserId(client), UserCardStatus.Expired, DateTimeOffset.UtcNow.AddMinutes(-1));
        }

        await AssertQrRejectedAsync(client, "ActiveCardRequired");
    }

    [Fact]
    public async Task CreateQr_WithOneUsableCardAmongUnusableOnes_ReturnsCreated()
    {
        using RedemptionFixture fixture = await CreateFixtureAsync();
        await AddCardAsync(fixture.CustomerId, UserCardStatus.Expired, DateTimeOffset.UtcNow.AddMinutes(-1));
        await AddCardAsync(fixture.CustomerId, UserCardStatus.PendingPayment, expiresAt: null);

        HttpResponseMessage response = await fixture.UserClient.PostAsync("/api/redemptions/qr", null);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task UsedToken_CannotBeRedeemedAgainWithAnotherKey()
    {
        using RedemptionFixture fixture = await CreateFixtureAsync();
        CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);
        ConfirmRedemptionRequest request = ConfirmRequest(token.Token, fixture.ItemId, "used-token-first");

        HttpResponseMessage first = await fixture.CashierClient.PostAsJsonAsync(
            "/api/provider/redemptions/confirm",
            request);
        HttpResponseMessage second = await fixture.CashierClient.PostAsJsonAsync(
            "/api/provider/redemptions/confirm",
            ConfirmRequest(token.Token, fixture.ItemId, "used-token-second"));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(1, await CountRedemptionsAsync(fixture.BranchId));
    }

    [Fact]
    public async Task InsufficientBalance_RollsBackDeductionsAndCountsAttemptSeparately()
    {
        using RedemptionFixture fixture = await CreateFixtureAsync(balanceAmount: 5m, itemPrice: 10m);
        CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);

        HttpResponseMessage response = await fixture.CashierClient.PostAsJsonAsync(
            "/api/provider/redemptions/confirm",
            ConfirmRequest(token.Token, fixture.ItemId, "insufficient-balance"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(5m, await GetRemainingBalanceAsync(fixture.BalanceId));
        Assert.Equal(0, await CountRedemptionsAsync(fixture.BranchId));
        Assert.Equal(1, await GetFailedAttemptsAsync(token.TokenId));
    }

    [Theory]
    [InlineData(100, "Card expired", "CardExpired")]
    [InlineData(5, "Insufficient balance", null)]
    public async Task CardExpiringAfterQrCreation_IsReportedOnlyWhenExpiryIsTheOnlyReason(
        int balanceAmount,
        string expectedTitle,
        string? expectedCode)
    {
        using RedemptionFixture fixture = await CreateFixtureAsync(balanceAmount: balanceAmount, itemPrice: 10m);
        CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            UserCard card = await db.UserCards.SingleAsync(item => item.UserId == fixture.CustomerId);
            card.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
        }

        HttpResponseMessage response = await fixture.CashierClient.PostAsJsonAsync(
            "/api/provider/redemptions/confirm",
            ConfirmRequest(token.Token, fixture.ItemId, $"expired-card-{balanceAmount}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(expectedTitle, problem.RootElement.GetProperty("title").GetString());
        Assert.Equal(
            expectedCode,
            problem.RootElement.TryGetProperty("code", out JsonElement code) ? code.GetString() : null);
        Assert.Equal(balanceAmount, await GetRemainingBalanceAsync(fixture.BalanceId));
        Assert.Equal(1, await GetFailedAttemptsAsync(token.TokenId));
    }

    [Fact]
    public async Task WrongCategoryBalance_IsNotUsableAndCountsBusinessFailure()
    {
        using RedemptionFixture fixture = await CreateFixtureAsync(
            balanceAmount: 100m,
            itemPrice: 10m,
            balanceCategoryIsWrong: true);
        CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);

        HttpResponseMessage response = await fixture.CashierClient.PostAsJsonAsync(
            "/api/provider/redemptions/confirm",
            ConfirmRequest(token.Token, fixture.ItemId, "wrong-category"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(100m, await GetRemainingBalanceAsync(fixture.BalanceId));
        Assert.Equal(1, await GetFailedAttemptsAsync(token.TokenId));
    }

    [Fact]
    public async Task DuplicateIdempotencyKey_ReturnsOriginalRedemptionWithoutSecondDeduction()
    {
        using RedemptionFixture fixture = await CreateFixtureAsync(balanceAmount: 100m, itemPrice: 10m);
        CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);
        ConfirmRedemptionRequest request = ConfirmRequest(token.Token, fixture.ItemId, "same-key");

        HttpResponseMessage first = await fixture.CashierClient.PostAsJsonAsync(
            "/api/provider/redemptions/confirm",
            request);
        RedemptionResponse firstResult =
            (await first.Content.ReadFromJsonAsync<RedemptionResponse>(JsonOptions))!;
        HttpResponseMessage replay = await fixture.CashierClient.PostAsJsonAsync(
            "/api/provider/redemptions/confirm",
            request);
        RedemptionResponse replayResult =
            (await replay.Content.ReadFromJsonAsync<RedemptionResponse>(JsonOptions))!;

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(firstResult.Id, replayResult.Id);
        Assert.Equal(90m, await GetRemainingBalanceAsync(fixture.BalanceId));
        Assert.Equal(1, await CountRedemptionsAsync(fixture.BranchId));
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        LedgerEntry redemptionEntry = await db.LedgerEntries
            .SingleAsync(entry => entry.ReferenceId == firstResult.Id);
        UserCardBalance balance = await db.UserCardBalances
            .SingleAsync(item => item.Id == fixture.BalanceId);
        Assert.Equal(90m, redemptionEntry.BalanceAfter);
        Assert.Equal(balance.RemainingAmount, redemptionEntry.BalanceAfter);
    }

    [Fact]
    public async Task SameIdempotencyKeyWithDifferentBasket_ReturnsConflictWithoutSecondDeduction()
    {
        using RedemptionFixture fixture = await CreateFixtureAsync(balanceAmount: 100m, itemPrice: 10m);
        CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);
        ConfirmRedemptionRequest request = ConfirmRequest(token.Token, fixture.ItemId, "same-key-basket");

        using HttpResponseMessage first = await fixture.CashierClient.PostAsJsonAsync(
            "/api/provider/redemptions/confirm",
            request);
        using HttpResponseMessage differentBasket = await fixture.CashierClient.PostAsJsonAsync(
            "/api/provider/redemptions/confirm",
            request with { Items = [new RedemptionItemRequest(fixture.ItemId, 2)] });
        string body = await differentBasket.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, differentBasket.StatusCode);
        Assert.Contains("redemption_confirmation_conflict", body, StringComparison.Ordinal);
        Assert.Equal(90m, await GetRemainingBalanceAsync(fixture.BalanceId));
        Assert.Equal(1, await CountRedemptionsAsync(fixture.BranchId));
        Assert.Equal(0, await GetFailedAttemptsAsync(token.TokenId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SameIdempotencyKeyWithAnotherCustomersQr_ReturnsConflictAndDeductsNothing(
        bool firstRedemptionPredatesTokenLink)
    {
        using RedemptionFixture fixture = await CreateFixtureAsync(balanceAmount: 100m, itemPrice: 10m);
        using RedemptionFixture other = await CreateFixtureAsync(balanceAmount: 100m, itemPrice: 10m);
        await MakeBalanceValidEverywhereAsync(other.BalanceId);
        CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);
        CreateRedemptionTokenResponse otherToken = await CreateQrAsync(other.UserClient);
        ConfirmRedemptionRequest request = ConfirmRequest(token.Token, fixture.ItemId, "same-key-customers");

        RedemptionResponse first = await ConfirmOkAsync(fixture.CashierClient, request);
        if (firstRedemptionPredatesTokenLink)
        {
            await ClearTokenLinkAsync(first.Id);
        }
        else
        {
            Assert.Equal(token.TokenId, await GetLinkedTokenIdAsync(first.Id));
        }

        await AssertConfirmConflictAsync(fixture.CashierClient, request with { Token = otherToken.Token });
        Assert.Equal(first.Id, (await ConfirmOkAsync(fixture.CashierClient, request)).Id);

        Assert.Equal(90m, await GetRemainingBalanceAsync(fixture.BalanceId));
        Assert.Equal(100m, await GetRemainingBalanceAsync(other.BalanceId));
        Assert.Equal(1, await CountRedemptionsAsync(fixture.BranchId));
        Assert.Equal(0, await GetFailedAttemptsAsync(otherToken.TokenId));

        // The rejected QR is still usable with a key of its own.
        await ConfirmOkAsync(
            fixture.CashierClient,
            request with { Token = otherToken.Token, IdempotencyKey = "second-customer-key" });
        Assert.Equal(90m, await GetRemainingBalanceAsync(other.BalanceId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SameIdempotencyKeyWithNewQrOfSameCustomer_ReturnsConflictAndDeductsNothing(
        bool firstRedemptionPredatesTokenLink)
    {
        using RedemptionFixture fixture = await CreateFixtureAsync(balanceAmount: 100m, itemPrice: 10m);
        CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);
        ConfirmRedemptionRequest request = ConfirmRequest(token.Token, fixture.ItemId, "same-key-new-qr");
        RedemptionResponse first = await ConfirmOkAsync(fixture.CashierClient, request);
        if (firstRedemptionPredatesTokenLink)
        {
            await ClearTokenLinkAsync(first.Id);
        }

        CreateRedemptionTokenResponse newToken = await CreateQrAsync(fixture.UserClient);
        await AssertConfirmConflictAsync(fixture.CashierClient, request with { Token = newToken.Token });

        Assert.Equal(90m, await GetRemainingBalanceAsync(fixture.BalanceId));
        Assert.Equal(1, await CountRedemptionsAsync(fixture.BranchId));
    }

    [Fact]
    public async Task GoodsRedemptionChangesOnlyGoodsBalanceInWalletSummary()
    {
        using RedemptionFixture fixture = await CreateFixtureAsync(
            includeOtherBalanceKinds: true);
        WalletSummaryResponse before = await GetWalletSummaryAsync(fixture.UserClient);
        CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);

        HttpResponseMessage response = await fixture.CashierClient.PostAsJsonAsync(
            "/api/provider/redemptions/confirm",
            ConfirmRequest(token.Token, fixture.ItemId, "wallet-goods-redemption"));
        RedemptionResponse redemption =
            (await response.Content.ReadFromJsonAsync<RedemptionResponse>(JsonOptions))!;
        WalletSummaryResponse after = await GetWalletSummaryAsync(fixture.UserClient);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(100m, before.GoodsBalance);
        Assert.Equal(50m, before.ServiceBalance);
        Assert.Equal(2m, Assert.Single(before.ServiceUnits).Units);
        Assert.Equal(90m, after.GoodsBalance);
        Assert.Equal(50m, after.ServiceBalance);
        Assert.Equal(2m, Assert.Single(after.ServiceUnits).Units);
        RedemptionAllocationResponse goodsAllocation =
            Assert.Single(Assert.Single(redemption.Lines).Allocations);
        Assert.Equal(CardPlanEntitlementKind.GoodsCredit, goodsAllocation.Kind);
        Assert.Equal(10m, goodsAllocation.AmountOrUnitsDeducted);
    }

    [Fact]
    public async Task ServiceRedemptionChangesOnlyServiceBalancesAndKeepsUnitsSeparate()
    {
        using RedemptionFixture fixture = await CreateFixtureAsync(
            itemType: CatalogItemType.Service,
            itemServiceCode: "WASH",
            includeOtherBalanceKinds: true);
        WalletSummaryResponse before = await GetWalletSummaryAsync(fixture.UserClient);
        CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);

        HttpResponseMessage response = await fixture.CashierClient.PostAsJsonAsync(
            "/api/provider/redemptions/confirm",
            ConfirmRequest(token.Token, fixture.ItemId, "wallet-service-redemption", 2));
        RedemptionResponse redemption =
            (await response.Content.ReadFromJsonAsync<RedemptionResponse>(JsonOptions))!;
        WalletSummaryResponse after = await GetWalletSummaryAsync(fixture.UserClient);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(50m, before.GoodsBalance);
        Assert.Equal(100m, before.ServiceBalance);
        Assert.Equal(1m, Assert.Single(before.ServiceUnits).Units);
        Assert.Equal(50m, after.GoodsBalance);
        Assert.Equal(90m, after.ServiceBalance);
        Assert.Equal(0m, Assert.Single(after.ServiceUnits).Units);
        Assert.Collection(
            Assert.Single(redemption.Lines).Allocations.OrderBy(item => item.Kind),
            allocation =>
            {
                Assert.Equal(CardPlanEntitlementKind.ServiceCredit, allocation.Kind);
                Assert.Equal(10m, allocation.AmountOrUnitsDeducted);
            },
            allocation =>
            {
                Assert.Equal(CardPlanEntitlementKind.ServiceUnits, allocation.Kind);
                Assert.Equal(1m, allocation.AmountOrUnitsDeducted);
            });
    }

    [Fact]
    public async Task CreatingNewQr_CancelsPreviousActiveToken()
    {
        using RedemptionFixture fixture = await CreateFixtureAsync();
        CreateRedemptionTokenResponse previous = await CreateQrAsync(fixture.UserClient);
        CreateRedemptionTokenResponse current = await CreateQrAsync(fixture.UserClient);

        RedemptionTokenStatusResponse? previousStatus = await (
                await fixture.UserClient.GetAsync(
                    $"/api/redemptions/qr/{previous.TokenId}/status"))
            .Content.ReadFromJsonAsync<RedemptionTokenStatusResponse>(JsonOptions);
        RedemptionTokenStatusResponse? currentStatus = await (
                await fixture.UserClient.GetAsync(
                    $"/api/redemptions/qr/{current.TokenId}/status"))
            .Content.ReadFromJsonAsync<RedemptionTokenStatusResponse>(JsonOptions);

        Assert.Equal(RedemptionTokenStatus.Cancelled, previousStatus!.Status);
        Assert.Equal(RedemptionTokenStatus.Active, currentStatus!.Status);
    }

    [Fact]
    public async Task CashierFromAnotherProvider_CannotRedeemItemsOutsideTheirProvider()
    {
        using RedemptionFixture fixture = await CreateFixtureAsync();
        HttpClient otherCashier = await CreateSecondProviderCashierAsync();
        using (otherCashier)
        {
            CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);

            HttpResponseMessage response = await otherCashier.PostAsJsonAsync(
                "/api/provider/redemptions/confirm",
                ConfirmRequest(token.Token, fixture.ItemId, "foreign-provider"));

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal(1, await GetFailedAttemptsAsync(token.TokenId));
            Assert.Equal(100m, await GetRemainingBalanceAsync(fixture.BalanceId));
        }
    }

    [Fact]
    public async Task DisabledBranch_CannotBeUsedByCashier()
    {
        using RedemptionFixture fixture = await CreateFixtureAsync();
        CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Branch branch = await db.Branches.SingleAsync(item => item.Id == fixture.BranchId);
            branch.IsActive = false;
            await db.SaveChangesAsync();
        }

        HttpResponseMessage response = await fixture.CashierClient.PostAsJsonAsync(
            "/api/provider/redemptions/scan",
            new RedemptionTokenRequest(token.Token));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AdminStaffAssignment_GrantsCashierPolicyRoleToManager()
    {
        using RedemptionFixture fixture = await CreateFixtureAsync();
        using HttpClient adminClient = await CreateUserClientAsync(Roles.Admin);
        using HttpClient managerClient = await CreateUserClientAsync(Roles.User);
        Guid managerId = GetUserId(managerClient);

        HttpResponseMessage response = await adminClient.PostAsJsonAsync(
            "/api/admin/staff",
            new
            {
                userId = managerId,
                branchId = fixture.BranchId,
                role = "Manager"
            });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AppUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        AppUser manager = (await users.FindByIdAsync(managerId.ToString()))!;
        Assert.True(await users.IsInRoleAsync(manager, Roles.Cashier));
    }

    [Fact]
    public async Task ConcurrentConfirms_NeverOverspendOneBalance()
    {
        using RedemptionFixture fixture = await CreateFixtureAsync(balanceAmount: 10m, itemPrice: 10m);
        CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);
        bool sqliteProvider;
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            sqliteProvider = db.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite";
        }

        HttpResponseMessage[] responses;
        if (sqliteProvider)
        {
            // The test factory shares one SQLite connection, which cannot host concurrent transactions.
            responses =
            [
                await fixture.CashierClient.PostAsJsonAsync(
                    "/api/provider/redemptions/confirm",
                    ConfirmRequest(token.Token, fixture.ItemId, "concurrent-one")),
                await fixture.CashierClient.PostAsJsonAsync(
                    "/api/provider/redemptions/confirm",
                    ConfirmRequest(token.Token, fixture.ItemId, "concurrent-two"))
            ];
        }
        else
        {
            Task<HttpResponseMessage> firstTask = fixture.CashierClient.PostAsJsonAsync(
                "/api/provider/redemptions/confirm",
                ConfirmRequest(token.Token, fixture.ItemId, "concurrent-one"));
            Task<HttpResponseMessage> secondTask = fixture.CashierClient.PostAsJsonAsync(
                "/api/provider/redemptions/confirm",
                ConfirmRequest(token.Token, fixture.ItemId, "concurrent-two"));
            responses = await Task.WhenAll(firstTask, secondTask);
        }

        int successCount = responses.Count(response => response.StatusCode == HttpStatusCode.OK);

        Assert.Equal(1, successCount);
        HttpResponseMessage unsuccessful = responses.Single(response => response.StatusCode != HttpStatusCode.OK);
        Assert.True(
            unsuccessful.StatusCode == HttpStatusCode.Conflict,
            await unsuccessful.Content.ReadAsStringAsync());
        Assert.Equal(0m, await GetRemainingBalanceAsync(fixture.BalanceId));
        Assert.Equal(1, await CountRedemptionsAsync(fixture.BranchId));
    }

    [Fact]
    public async Task FifthBusinessFailure_LocksTokenAndRequiresNewQr()
    {
        using RedemptionFixture fixture = await CreateFixtureAsync();
        CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);

        HttpResponseMessage? finalResponse = null;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            finalResponse = await fixture.CashierClient.PostAsJsonAsync(
                "/api/provider/redemptions/confirm",
                ConfirmRequest(token.Token, Guid.NewGuid(), $"invalid-item-{attempt}"));
        }

        Assert.Equal((HttpStatusCode)423, finalResponse!.StatusCode);
        Assert.Equal(5, await GetFailedAttemptsAsync(token.TokenId));
        Assert.Equal(0, await CountRedemptionsAsync(fixture.BranchId));
    }

    [Fact]
    public async Task RejectedQuotes_NeverCountTowardTheLock()
    {
        using RedemptionFixture fixture = await CreateFixtureAsync(balanceAmount: 10m, itemPrice: 10m);
        CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);

        for (int attempt = 0; attempt < 6; attempt++)
        {
            HttpResponseMessage quote = await fixture.CashierClient.PostAsJsonAsync(
                "/api/provider/redemptions/quote",
                new RedemptionQuoteRequest(
                    token.Token,
                    [new RedemptionItemRequest(fixture.ItemId, 2)]));
            Assert.Equal(HttpStatusCode.BadRequest, quote.StatusCode);
        }

        Assert.Equal(0, await GetFailedAttemptsAsync(token.TokenId));
        HttpResponseMessage confirm = await fixture.CashierClient.PostAsJsonAsync(
            "/api/provider/redemptions/confirm",
            ConfirmRequest(token.Token, fixture.ItemId, "confirm-after-rejected-quotes"));
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
    }

    [Fact]
    public async Task QuoteIsWriteFree_AndUserCannotCallCashierEndpoints()
    {
        using RedemptionFixture fixture = await CreateFixtureAsync(balanceAmount: 100m, itemPrice: 10m);
        CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);

        HttpResponseMessage quote = await fixture.CashierClient.PostAsJsonAsync(
            "/api/provider/redemptions/quote",
            new RedemptionQuoteRequest(
                token.Token,
                [new RedemptionItemRequest(fixture.ItemId, 1)]));
        HttpResponseMessage userScan = await fixture.UserClient.PostAsJsonAsync(
            "/api/provider/redemptions/scan",
            new RedemptionTokenRequest(token.Token));

        Assert.Equal(HttpStatusCode.OK, quote.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, userScan.StatusCode);
        Assert.Equal(100m, await GetRemainingBalanceAsync(fixture.BalanceId));
        Assert.Equal(0, await CountRedemptionsAsync(fixture.BranchId));
        Assert.Equal(0, await GetFailedAttemptsAsync(token.TokenId));
    }

    [Fact]
    public async Task UserCanOnlyReadOwnQrTokenStatus()
    {
        using RedemptionFixture fixture = await CreateFixtureAsync();
        using HttpClient otherUser = await CreateUserClientAsync(Roles.User);
        CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);

        HttpResponseMessage response = await otherUser.GetAsync(
            $"/api/redemptions/qr/{token.TokenId}/status");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private async Task<RedemptionFixture> CreateFixtureAsync(
        decimal balanceAmount = 100m,
        decimal itemPrice = 10m,
        bool balanceCategoryIsWrong = false,
        DateTimeOffset? expiresAt = null,
        CatalogItemType itemType = CatalogItemType.Goods,
        string? itemServiceCode = null,
        bool includeOtherBalanceKinds = false)
    {
        HttpClient userClient = await CreateUserClientAsync(Roles.User);
        HttpClient cashierClient = await CreateUserClientAsync(Roles.Cashier);
        Guid categoryId = Guid.CreateVersion7();
        Guid providerId = Guid.CreateVersion7();
        Guid branchId = Guid.CreateVersion7();
        Guid itemId = Guid.CreateVersion7();
        Guid balanceId = Guid.CreateVersion7();

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Guid customerId = GetUserId(userClient);
        Guid cashierId = GetUserId(cashierClient);
        db.Categories.Add(new Category
        {
            Id = categoryId,
            Name = $"Redemption category {categoryId:N}",
            NameAr = "فئة",
            IsActive = true
        });
        db.Providers.Add(new Provider
        {
            Id = providerId,
            CategoryId = categoryId,
            Name = $"Redemption provider {providerId:N}",
            OwnerUserId = customerId,
            IsActive = true
        });
        db.Branches.Add(new Branch
        {
            Id = branchId,
            ProviderId = providerId,
            Name = "Main branch",
            Address = "Address",
            Latitude = 0m,
            Longitude = 0m,
            IsActive = true
        });
        db.StaffMembers.Add(new StaffMember
        {
            UserId = cashierId,
            BranchId = branchId,
            Role = StaffRole.Cashier,
            IsActive = true
        });
        db.CatalogItems.Add(new CatalogItem
        {
            Id = itemId,
            ProviderId = providerId,
            Type = itemType,
            Name = "Test good",
            Price = itemPrice,
            ServiceCode = itemServiceCode,
            IsActive = true
        });
        var card = new UserCard
        {
            UserId = customerId,
            CardPlanId = Guid.CreateVersion7(),
            CardPlanGroupId = Guid.CreateVersion7(),
            PurchasedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            ActivatedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            ExpiresAt = expiresAt ?? DateTimeOffset.UtcNow.AddDays(10),
            Status = UserCardStatus.Active,
            PricePaid = 100m,
            PlanName = "Test card",
            GroupName = "Test group",
            GroupType = CardPlanGroupType.Group
        };
        db.UserCards.Add(card);
        CardPlanEntitlementKind primaryKind = itemType == CatalogItemType.Goods
            ? CardPlanEntitlementKind.GoodsCredit
            : CardPlanEntitlementKind.ServiceCredit;
        var primaryBalance = new UserCardBalance
        {
            Id = balanceId,
            UserCard = card,
            Kind = primaryKind,
            CategoryId = balanceCategoryIsWrong ? Guid.CreateVersion7() : categoryId,
            InitialAmount = balanceAmount,
            RemainingAmount = balanceAmount
        };
        db.UserCardBalances.Add(primaryBalance);
        if (includeOtherBalanceKinds)
        {
            if (itemType == CatalogItemType.Goods)
            {
                db.UserCardBalances.AddRange(
                    new UserCardBalance
                    {
                        UserCard = card,
                        Kind = CardPlanEntitlementKind.ServiceCredit,
                        InitialAmount = 50m,
                        RemainingAmount = 50m
                    },
                    new UserCardBalance
                    {
                        UserCard = card,
                        Kind = CardPlanEntitlementKind.ServiceUnits,
                        CategoryId = categoryId,
                        ServiceCode = "WASH",
                        InitialAmount = 2m,
                        RemainingAmount = 2m
                    });
            }
            else
            {
                db.UserCardBalances.AddRange(
                    new UserCardBalance
                    {
                        UserCard = card,
                        Kind = CardPlanEntitlementKind.GoodsCredit,
                        InitialAmount = 50m,
                        RemainingAmount = 50m
                    },
                    new UserCardBalance
                    {
                        UserCard = card,
                        Kind = CardPlanEntitlementKind.ServiceUnits,
                        CategoryId = categoryId,
                        ServiceCode = itemServiceCode,
                        InitialAmount = 1m,
                        RemainingAmount = 1m
                    });
            }
        }
        await db.SaveChangesAsync();

        return new RedemptionFixture(
            userClient,
            cashierClient,
            customerId,
            cashierId,
            categoryId,
            providerId,
            branchId,
            itemId,
            balanceId);
    }

    private async Task<HttpClient> CreateSecondProviderCashierAsync()
    {
        HttpClient client = await CreateUserClientAsync(Roles.Cashier);
        Guid categoryId = Guid.CreateVersion7();
        Guid providerId = Guid.CreateVersion7();
        Guid branchId = Guid.CreateVersion7();
        Guid cashierId = GetUserId(client);
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Categories.Add(new Category
        {
            Id = categoryId,
            Name = $"Other category {categoryId:N}",
            NameAr = "فئة أخرى",
            IsActive = true
        });
        db.Providers.Add(new Provider
        {
            Id = providerId,
            CategoryId = categoryId,
            Name = $"Other provider {providerId:N}",
            OwnerUserId = cashierId,
            IsActive = true
        });
        db.Branches.Add(new Branch
        {
            Id = branchId,
            ProviderId = providerId,
            Name = "Other branch",
            Address = "Other address",
            Latitude = 0m,
            Longitude = 0m,
            IsActive = true
        });
        db.StaffMembers.Add(new StaffMember
        {
            UserId = cashierId,
            BranchId = branchId,
            Role = StaffRole.Manager,
            IsActive = true
        });
        await db.SaveChangesAsync();
        return client;
    }

    private async Task AddCardAsync(Guid userId, UserCardStatus status, DateTimeOffset? expiresAt)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.UserCards.Add(new UserCard
        {
            UserId = userId,
            CardPlanId = Guid.CreateVersion7(),
            CardPlanGroupId = Guid.CreateVersion7(),
            PurchasedAt = DateTimeOffset.UtcNow.AddMinutes(-2),
            ExpiresAt = expiresAt,
            Status = status,
            PricePaid = 100m,
            PlanName = "Extra card",
            GroupName = "Test group",
            GroupType = CardPlanGroupType.Group
        });
        await db.SaveChangesAsync();
    }

    private static async Task AssertQrRejectedAsync(HttpClient userClient, string expectedCode)
    {
        HttpResponseMessage response = await userClient.PostAsync("/api/redemptions/qr", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Active card required", problem.RootElement.GetProperty("title").GetString());
        Assert.Equal(expectedCode, problem.RootElement.GetProperty("code").GetString());
    }

    private async Task<CreateRedemptionTokenResponse> CreateQrAsync(HttpClient userClient)
    {
        HttpResponseMessage response = await userClient.PostAsync("/api/redemptions/qr", null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        CreateRedemptionTokenResponse? token =
            await response.Content.ReadFromJsonAsync<CreateRedemptionTokenResponse>(JsonOptions);
        Assert.NotNull(token);

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        RedemptionToken persisted = await db.RedemptionTokens.SingleAsync(item => item.Id == token.TokenId);
        Assert.NotEqual(token.Token, persisted.TokenHash);
        Assert.Equal(64, persisted.TokenHash.Length);
        return token;
    }

    private async Task<HttpClient> CreateUserClientAsync(string role)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AppUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        ITokenService tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
        string email = $"phase5-{role.ToLowerInvariant()}-{Guid.NewGuid():N}@example.com";
        var user = new AppUser
        {
            Email = email,
            UserName = email,
            DisplayName = "QR customer",
            EmailConfirmed = true
        };
        Assert.True((await users.CreateAsync(user, "UserPass1")).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);

        AccessToken token = tokenService.CreateAccessToken(user, [role]);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token.Token);
        return client;
    }

    private async Task<decimal> GetRemainingBalanceAsync(Guid balanceId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.UserCardBalances
            .Where(balance => balance.Id == balanceId)
            .Select(balance => balance.RemainingAmount)
            .SingleAsync();
    }

    private static async Task<WalletSummaryResponse> GetWalletSummaryAsync(HttpClient userClient)
    {
        HttpResponseMessage response = await userClient.GetAsync("/api/wallet/summary");
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        return (await response.Content.ReadFromJsonAsync<WalletSummaryResponse>(JsonOptions))!;
    }

    private async Task<int> GetFailedAttemptsAsync(Guid tokenId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.RedemptionTokens
            .Where(token => token.Id == tokenId)
            .Select(token => token.FailedAttempts)
            .SingleAsync();
    }

    private static async Task<RedemptionResponse> ConfirmOkAsync(
        HttpClient cashierClient,
        ConfirmRedemptionRequest request)
    {
        using HttpResponseMessage response = await cashierClient.PostAsJsonAsync(
            "/api/provider/redemptions/confirm",
            request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<RedemptionResponse>(JsonOptions))!;
    }

    private static async Task AssertConfirmConflictAsync(
        HttpClient cashierClient,
        ConfirmRedemptionRequest request)
    {
        using HttpResponseMessage response = await cashierClient.PostAsJsonAsync(
            "/api/provider/redemptions/confirm",
            request);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains(
            "redemption_confirmation_conflict",
            await response.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    private async Task MakeBalanceValidEverywhereAsync(Guid balanceId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.UserCardBalances
            .Where(item => item.Id == balanceId)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.CategoryId, (Guid?)null));
    }

    private async Task ClearTokenLinkAsync(Guid redemptionId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Redemptions
            .Where(item => item.Id == redemptionId)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.RedemptionTokenId, (Guid?)null));
    }

    private async Task<Guid?> GetLinkedTokenIdAsync(Guid redemptionId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Redemptions
            .Where(item => item.Id == redemptionId)
            .Select(item => item.RedemptionTokenId)
            .SingleAsync();
    }

    private async Task<int> CountRedemptionsAsync(Guid branchId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Redemptions.CountAsync(redemption => redemption.BranchId == branchId);
    }

    private static ConfirmRedemptionRequest ConfirmRequest(
        string token,
        Guid itemId,
        string idempotencyKey,
        int quantity = 1)
        => new(token, [new RedemptionItemRequest(itemId, quantity)], idempotencyKey);

    private static Guid GetUserId(HttpClient client)
        => Guid.Parse(
            new JwtSecurityTokenHandler()
                .ReadJwtToken(client.DefaultRequestHeaders.Authorization!.Parameter)
                .Subject);

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private sealed record RedemptionFixture(
        HttpClient UserClient,
        HttpClient CashierClient,
        Guid CustomerId,
        Guid CashierId,
        Guid CategoryId,
        Guid ProviderId,
        Guid BranchId,
        Guid ItemId,
        Guid BalanceId) : IDisposable
    {
        public void Dispose()
        {
            UserClient.Dispose();
            CashierClient.Dispose();
        }
    }
}
