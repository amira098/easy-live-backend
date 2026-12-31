using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.Cards;
using MoneyGrowth.Api.Features.Redemptions;
using MoneyGrowth.Api.Features.Settlements;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

public sealed class SqlServerConcurrencyTests
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    [SqlServerFact]
    public async Task ConcurrentRedemptionConfirms_NeverOverspendAndConsumeQrOnce()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        using var factory = new SqlServerApiFactory(database.ConnectionString);
        using RedemptionFixture fixture = await CreateRedemptionFixtureAsync(factory, 100m, 5m);
        CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);
        Task<HttpResponseMessage>[] tasks = Enumerable.Range(0, 20)
            .Select(index => fixture.CashierClient.PostAsJsonAsync(
                "/api/provider/redemptions/confirm",
                ConfirmRequest(token.Token, fixture.ItemId, $"concurrent-{index:D2}")))
            .ToArray();
        HttpResponseMessage[] responses = await Task.WhenAll(tasks);

        HttpResponseMessage[] successes = responses
            .Where(response => response.StatusCode == HttpStatusCode.OK)
            .ToArray();
        HttpResponseMessage[] losers = responses
            .Where(response => response.StatusCode != HttpStatusCode.OK)
            .ToArray();
        Assert.Single(successes);
        Assert.Equal(19, losers.Length);
        Assert.All(responses, response =>
            Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode));
        Assert.All(losers, response =>
            Assert.True(
                response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.BadRequest or
                    (HttpStatusCode)423,
                $"Unexpected status: {response.StatusCode}"));

        RedemptionResponse result =
            (await successes[0].Content.ReadFromJsonAsync<RedemptionResponse>(JsonOptions))!;
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        UserCardBalance balance = await db.UserCardBalances
            .SingleAsync(item => item.Id == fixture.BalanceId);
        List<LedgerEntry> entries = await db.LedgerEntries
            .Where(entry => entry.UserCardBalanceId == fixture.BalanceId)
            .OrderBy(entry => entry.CreatedAt)
            .ThenBy(entry => entry.Id)
            .ToListAsync();
        decimal deducted = entries
            .Where(entry => entry.ReferenceType == "Redemption")
            .Sum(entry => -entry.Amount);

        Assert.True(balance.RemainingAmount >= 0m);
        Assert.True(deducted <= 100m);
        Assert.Equal(95m, balance.RemainingAmount);
        Assert.Equal(5m, deducted);
        Assert.Equal(95m, entries.Single(entry =>
            entry.ReferenceType == "Redemption" &&
            entry.ReferenceId == result.Id).BalanceAfter);
        Assert.Equal(1, await db.Redemptions.CountAsync(item =>
            item.BranchId == fixture.BranchId));
        Assert.Equal(RedemptionTokenStatus.Used, (await db.RedemptionTokens
            .SingleAsync(item => item.Id == token.TokenId)).Status);

        decimal expected = 100m;
        foreach (LedgerEntry entry in entries)
        {
            expected += entry.Amount;
            Assert.Equal(expected, entry.BalanceAfter);
        }

        foreach (HttpResponseMessage response in responses)
        {
            response.Dispose();
        }
    }

    [SqlServerFact]
    public async Task ParallelIdempotencyCalls_DeductOnceAndReturnSameResult()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        using var factory = new SqlServerApiFactory(database.ConnectionString);

        for (int iteration = 0; iteration < 5; iteration++)
        {
            using RedemptionFixture fixture = await CreateRedemptionFixtureAsync(factory, 100m, 5m);
            CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);
            string idempotencyKey = $"parallel-idempotency-{iteration}";
            ConfirmRedemptionRequest request = ConfirmRequest(token.Token, fixture.ItemId, idempotencyKey);
            HttpResponseMessage[] responses = await Task.WhenAll(
                Enumerable.Range(0, 20)
                    .Select(_ => fixture.CashierClient.PostAsJsonAsync(
                        "/api/provider/redemptions/confirm",
                        request)));

            string diagnostics = $"iteration {iteration}: {await DescribeResponsesAsync(responses)}";
            Assert.True(
                responses.All(response => response.StatusCode == HttpStatusCode.OK),
                diagnostics);
            RedemptionResponse[] results = (await Task.WhenAll(
                    responses.Select(response =>
                        response.Content.ReadFromJsonAsync<RedemptionResponse>(JsonOptions))))
                .Select(result => result!)
                .ToArray();
            Guid redemptionId = results[0].Id;
            Assert.All(results, result => Assert.Equal(redemptionId, result.Id));
            Assert.All(results, result => Assert.Equal(idempotencyKey, result.IdempotencyKey));
            await AssertDeductedOnceAsync(factory, fixture, redemptionId);

            using HttpResponseMessage differentBasket = await fixture.CashierClient.PostAsJsonAsync(
                "/api/provider/redemptions/confirm",
                request with { Items = [new RedemptionItemRequest(fixture.ItemId, 2)] });
            string differentBasketBody = await differentBasket.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Conflict, differentBasket.StatusCode);
            Assert.Equal(
                "redemption_confirmation_conflict",
                ReadProblemDetail(differentBasketBody, "code"));
            await AssertDeductedOnceAsync(factory, fixture, redemptionId);

            foreach (HttpResponseMessage response in responses)
            {
                response.Dispose();
            }

            await AssertSameKeyForTwoCustomersRedeemsOnlyOneAsync(factory, iteration);
        }
    }

    [SqlServerFact]
    public async Task ParallelSettlementGeneration_UsesUniqueLiveLineAndFailsCleanly()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        using var factory = new SqlServerApiFactory(database.ConnectionString);
        using HttpClient adminClient = await CreateUserClientAsync(factory, Roles.Admin);
        DateOnly today = CairoPeriodResolver.CairoDate(DateTimeOffset.UtcNow);
        DateTimeOffset fixtureNow = CairoPeriodResolver
            .ResolveInclusiveDates(today, today)
            .Start
            .AddMinutes(1);
        SettlementFixture controlFixture =
            await CreateSettlementFixtureAsync(factory, fixtureNow);
        var controlRequest = new GenerateSettlementRequest(controlFixture.ProviderId, today, today);
        HttpResponseMessage controlResponse = await adminClient.PostAsJsonAsync(
            "/api/admin/settlements/generate",
            controlRequest);
        string controlDiagnostics = await DescribeResponsesAsync(controlResponse);
        Assert.True(
            controlResponse.StatusCode == HttpStatusCode.Created,
            controlDiagnostics);
        controlResponse.Dispose();

        SettlementFixture fixture =
            await CreateSettlementFixtureAsync(factory, fixtureNow);
        var request = new GenerateSettlementRequest(fixture.ProviderId, today, today);
        HttpResponseMessage[] responses = await Task.WhenAll(
            adminClient.PostAsJsonAsync("/api/admin/settlements/generate", request),
            adminClient.PostAsJsonAsync("/api/admin/settlements/generate", request));

        string diagnostics = await DescribeResponsesAsync(responses);
        Assert.True(
            responses.Count(response =>
                response.StatusCode == HttpStatusCode.Created) == 1,
            diagnostics);
        Assert.True(
            responses.Count(response =>
                response.StatusCode == HttpStatusCode.Conflict) == 1,
            diagnostics);
        Assert.All(responses, response =>
            Assert.True(
                response.StatusCode != HttpStatusCode.InternalServerError,
                diagnostics));

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Settlements.CountAsync(item =>
            item.ProviderId == fixture.ProviderId &&
            !item.IsDeleted));
        Assert.Equal(1, await db.SettlementLines.CountAsync(line =>
            line.Kind == SettlementLineKind.Redemption &&
            line.RedemptionId == fixture.RedemptionId &&
            !line.Settlement.IsDeleted));

        foreach (HttpResponseMessage response in responses)
        {
            response.Dispose();
        }
    }

    [SqlServerFact]
    public async Task ParallelSettlementGeneration_EightCallsRemainCleanAcrossFiveIterations()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        using var factory = new SqlServerApiFactory(database.ConnectionString);
        using HttpClient adminClient = await CreateUserClientAsync(factory, Roles.Admin);
        DateOnly today = CairoPeriodResolver.CairoDate(DateTimeOffset.UtcNow);
        DateTimeOffset fixtureNow = CairoPeriodResolver
            .ResolveInclusiveDates(today, today)
            .Start
            .AddMinutes(1);

        for (int iteration = 0; iteration < 5; iteration++)
        {
            SettlementFixture fixture =
                await CreateSettlementFixtureAsync(factory, fixtureNow);
            var request = new GenerateSettlementRequest(fixture.ProviderId, today, today);
            HttpResponseMessage[] responses = await Task.WhenAll(
                Enumerable.Range(0, 8)
                    .Select(_ => adminClient.PostAsJsonAsync(
                        "/api/admin/settlements/generate",
                        request)));

            string diagnostics = await DescribeResponsesAsync(responses);
            Assert.True(
                responses.Count(response =>
                    response.StatusCode == HttpStatusCode.Created) == 1,
                diagnostics);
            Assert.True(
                responses.Count(response =>
                    response.StatusCode == HttpStatusCode.Conflict) == 7,
                diagnostics);
            Assert.True(
                responses.All(response =>
                    response.StatusCode != HttpStatusCode.InternalServerError),
                diagnostics);

            using IServiceScope scope = factory.Services.CreateScope();
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.Settlements.CountAsync(item =>
                item.ProviderId == fixture.ProviderId &&
                !item.IsDeleted));
            Assert.Equal(1, await db.SettlementLines.CountAsync(line =>
                line.Kind == SettlementLineKind.Redemption &&
                line.RedemptionId == fixture.RedemptionId &&
                !line.Settlement.IsDeleted));

            foreach (HttpResponseMessage response in responses)
            {
                response.Dispose();
            }
        }
    }

    [SqlServerFact]
    public async Task ParallelActivation_CreatesBalancesAndPurchaseLedgerOnce()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        using var factory = new SqlServerApiFactory(database.ConnectionString);
        using HttpClient adminClient = await CreateUserClientAsync(factory, Roles.Admin);
        Guid cardId = await CreatePendingCardAsync(factory);
        HttpResponseMessage[] responses = await Task.WhenAll(
            Enumerable.Range(0, 10)
                .Select(_ => adminClient.PostAsync(
                    $"/api/admin/cards/{cardId}/activate",
                    null)));

        Assert.All(responses, response =>
            Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.UserCardBalances.CountAsync(item =>
            item.UserCardId == cardId));
        Assert.Equal(1, await db.LedgerEntries.CountAsync(entry =>
            entry.ReferenceType == "UserCard" &&
            entry.ReferenceId == cardId &&
            entry.Type == LedgerEntryType.Purchase));

        foreach (HttpResponseMessage response in responses)
        {
            response.Dispose();
        }
    }

    [SqlServerFact]
    public async Task ParallelReversal_RestoresBalanceOnceAndOtherCallGetsConflict()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        using var factory = new SqlServerApiFactory(database.ConnectionString);
        using HttpClient adminClient = await CreateUserClientAsync(factory, Roles.Admin);
        ReversalFixture controlFixture = await CreateReversalFixtureAsync(factory);
        HttpResponseMessage controlResponse = await adminClient.PostAsJsonAsync(
            $"/api/admin/redemptions/{controlFixture.RedemptionId}/reverse",
            new ReverseRedemptionRequest("Sequential reversal control"));
        string controlDiagnostics = await DescribeResponsesAsync(controlResponse);
        Assert.True(
            controlResponse.StatusCode == HttpStatusCode.OK,
            controlDiagnostics);
        controlResponse.Dispose();

        ReversalFixture fixture = await CreateReversalFixtureAsync(factory);
        HttpResponseMessage[] responses = await Task.WhenAll(
            adminClient.PostAsJsonAsync(
                $"/api/admin/redemptions/{fixture.RedemptionId}/reverse",
                new ReverseRedemptionRequest("Parallel reversal")),
            adminClient.PostAsJsonAsync(
                $"/api/admin/redemptions/{fixture.RedemptionId}/reverse",
                new ReverseRedemptionRequest("Parallel reversal")));

        string diagnostics = await DescribeResponsesAsync(responses);
        Assert.True(
            responses.Count(response =>
                response.StatusCode == HttpStatusCode.OK) == 1,
            diagnostics);
        Assert.True(
            responses.Count(response =>
                response.StatusCode == HttpStatusCode.Conflict) == 1,
            diagnostics);
        Assert.All(responses, response =>
            Assert.True(
                response.StatusCode != HttpStatusCode.InternalServerError,
                diagnostics));

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(100m, await db.UserCardBalances
            .Where(item => item.Id == fixture.BalanceId)
            .Select(item => item.RemainingAmount)
            .SingleAsync());
        Assert.Equal(1, await db.LedgerEntries.CountAsync(entry =>
            entry.ReferenceType == "RedemptionReversal" &&
            entry.ReferenceId == fixture.RedemptionId));

        foreach (HttpResponseMessage response in responses)
        {
            response.Dispose();
        }
    }

    [SqlServerFact]
    public async Task ParallelAdjustmentAndRedemption_PreserveFinalBalanceAndNeverGoNegative()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        using var factory = new SqlServerApiFactory(database.ConnectionString);
        using HttpClient adminClient = await CreateUserClientAsync(factory, Roles.Admin);
        using RedemptionFixture fixture = await CreateRedemptionFixtureAsync(factory, 100m, 10m);
        CreateRedemptionTokenResponse token = await CreateQrAsync(fixture.UserClient);
        Task<HttpResponseMessage> adjustmentTask = adminClient.PostAsJsonAsync(
            $"/api/admin/balances/{fixture.BalanceId}/adjust",
            new AdjustBalanceRequest(20m, "Concurrent adjustment"));
        Task<HttpResponseMessage> redemptionTask = fixture.CashierClient.PostAsJsonAsync(
            "/api/provider/redemptions/confirm",
            ConfirmRequest(token.Token, fixture.ItemId, "adjustment-race"));
        HttpResponseMessage[] responses = await Task.WhenAll(adjustmentTask, redemptionTask);
        HttpResponseMessage adjustment = responses[0];
        HttpResponseMessage redemption = responses[1];

        Assert.True(adjustment.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict);
        Assert.True(redemption.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict);
        Assert.NotEqual(HttpStatusCode.InternalServerError, adjustment.StatusCode);
        Assert.NotEqual(HttpStatusCode.InternalServerError, redemption.StatusCode);

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        decimal remaining = await db.UserCardBalances
            .Where(item => item.Id == fixture.BalanceId)
            .Select(item => item.RemainingAmount)
            .SingleAsync();
        decimal expected = 100m;
        if (adjustment.StatusCode == HttpStatusCode.OK)
        {
            expected += 20m;
        }

        if (redemption.StatusCode == HttpStatusCode.OK)
        {
            expected -= 10m;
        }

        Assert.Equal(expected, remaining);
        Assert.True(remaining >= 0m);
        adjustment.Dispose();
        redemption.Dispose();
    }

    /// <summary>
    /// Two customers at one cashier, one shared key, parallel calls: only one customer is redeemed, and no call for
    /// the other customer may succeed or see that redemption.
    /// </summary>
    private static async Task AssertSameKeyForTwoCustomersRedeemsOnlyOneAsync(
        SqlServerApiFactory factory,
        int iteration)
    {
        using RedemptionFixture fixture = await CreateRedemptionFixtureAsync(factory, 100m, 5m);
        (HttpClient secondClient, Guid secondBalanceId) = await CreateCustomerWithBalanceAsync(factory, 100m);
        using HttpClient secondCustomer = secondClient;
        CreateRedemptionTokenResponse[] tokens =
            [await CreateQrAsync(fixture.UserClient), await CreateQrAsync(secondCustomer)];
        Guid[] balanceIds = [fixture.BalanceId, secondBalanceId];
        string idempotencyKey = $"two-customers-{iteration}";

        HttpResponseMessage[] responses = await Task.WhenAll(
            Enumerable.Range(0, 20)
                .Select(index => fixture.CashierClient.PostAsJsonAsync(
                    "/api/provider/redemptions/confirm",
                    ConfirmRequest(tokens[index % 2].Token, fixture.ItemId, idempotencyKey))));
        string diagnostics = $"two customers {iteration}: {await DescribeResponsesAsync(responses)}";

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Redemption redemption = await db.Redemptions
            .SingleAsync(item => item.BranchId == fixture.BranchId);
        int winner = redemption.UserId == GetUserId(fixture.UserClient) ? 0 : 1;
        int loser = 1 - winner;
        for (int index = 0; index < responses.Length; index++)
        {
            string body = await responses[index].Content.ReadAsStringAsync();
            if (index % 2 == winner)
            {
                Assert.True(responses[index].StatusCode == HttpStatusCode.OK, diagnostics);
                Assert.Equal(
                    redemption.Id,
                    JsonSerializer.Deserialize<RedemptionResponse>(body, JsonOptions)!.Id);
            }
            else
            {
                Assert.True(responses[index].StatusCode == HttpStatusCode.Conflict, diagnostics);
                Assert.Equal("redemption_confirmation_conflict", ReadProblemDetail(body, "code"));
            }

            responses[index].Dispose();
        }

        Dictionary<Guid, decimal> remaining = await db.UserCardBalances
            .Where(item => balanceIds.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, item => item.RemainingAmount);
        Assert.Equal(95m, remaining[balanceIds[winner]]);
        Assert.Equal(100m, remaining[balanceIds[loser]]);
        LedgerEntry entry = await db.LedgerEntries
            .SingleAsync(item => balanceIds.Contains(item.UserCardBalanceId));
        Assert.Equal(balanceIds[winner], entry.UserCardBalanceId);
        Assert.Equal(-5m, entry.Amount);
        RedemptionToken loserToken = await db.RedemptionTokens
            .SingleAsync(item => item.Id == tokens[loser].TokenId);
        Assert.Equal(RedemptionTokenStatus.Active, loserToken.Status);
        Assert.Equal(0, loserToken.FailedAttempts);
    }

    private static async Task<(HttpClient Client, Guid BalanceId)> CreateCustomerWithBalanceAsync(
        SqlServerApiFactory factory,
        decimal balanceAmount)
    {
        HttpClient client = await CreateUserClientAsync(factory, Roles.User);
        var balance = new UserCardBalance
        {
            UserCard = new UserCard
            {
                UserId = GetUserId(client),
                CardPlanId = Guid.CreateVersion7(),
                CardPlanGroupId = Guid.CreateVersion7(),
                PurchasedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
                ActivatedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(10),
                Status = UserCardStatus.Active,
                PricePaid = 100m,
                PlanName = "Concurrency card",
                GroupName = "Concurrency group",
                GroupType = CardPlanGroupType.Group
            },
            Kind = CardPlanEntitlementKind.GoodsCredit,
            InitialAmount = balanceAmount,
            RemainingAmount = balanceAmount,
            RowVersion = [1]
        };
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.UserCardBalances.Add(balance);
        await db.SaveChangesAsync();
        return (client, balance.Id);
    }

    private static async Task AssertDeductedOnceAsync(
        SqlServerApiFactory factory,
        RedemptionFixture fixture,
        Guid redemptionId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Redemption redemption = await db.Redemptions
            .SingleAsync(item => item.BranchId == fixture.BranchId);
        Assert.Equal(redemptionId, redemption.Id);
        LedgerEntry entry = await db.LedgerEntries
            .SingleAsync(item => item.UserCardBalanceId == fixture.BalanceId);
        Assert.Equal("Redemption", entry.ReferenceType);
        Assert.Equal(redemptionId, entry.ReferenceId);
        Assert.Equal(-5m, entry.Amount);
        Assert.Equal(95m, entry.BalanceAfter);
        Assert.Equal(95m, await db.UserCardBalances
            .Where(item => item.Id == fixture.BalanceId)
            .Select(item => item.RemainingAmount)
            .SingleAsync());
    }

    private static async Task<RedemptionFixture> CreateRedemptionFixtureAsync(
        SqlServerApiFactory factory,
        decimal balanceAmount,
        decimal itemPrice)
    {
        HttpClient userClient = await CreateUserClientAsync(factory, Roles.User);
        HttpClient cashierClient = await CreateUserClientAsync(factory, Roles.Cashier);
        Guid customerId = GetUserId(userClient);
        Guid cashierId = GetUserId(cashierClient);
        Guid categoryId = Guid.CreateVersion7();
        Guid providerId = Guid.CreateVersion7();
        Guid branchId = Guid.CreateVersion7();
        Guid itemId = Guid.CreateVersion7();
        Guid balanceId = Guid.CreateVersion7();

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Categories.Add(new Category
        {
            Id = categoryId,
            Name = $"Concurrency category {categoryId:N}",
            NameAr = "فئة",
            IsActive = true
        });
        db.Providers.Add(new Provider
        {
            Id = providerId,
            CategoryId = categoryId,
            Name = $"Concurrency provider {providerId:N}",
            OwnerUserId = customerId,
            IsActive = true
        });
        db.Branches.Add(new Branch
        {
            Id = branchId,
            ProviderId = providerId,
            Name = "Concurrency branch",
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
            Type = CatalogItemType.Goods,
            Name = "Concurrency item",
            Price = itemPrice,
            IsActive = true
        });
        var card = new UserCard
        {
            UserId = customerId,
            CardPlanId = Guid.CreateVersion7(),
            CardPlanGroupId = Guid.CreateVersion7(),
            PurchasedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            ActivatedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(10),
            Status = UserCardStatus.Active,
            PricePaid = 100m,
            PlanName = "Concurrency card",
            GroupName = "Concurrency group",
            GroupType = CardPlanGroupType.Group
        };
        db.UserCards.Add(card);
        db.UserCardBalances.Add(new UserCardBalance
        {
            Id = balanceId,
            UserCard = card,
            Kind = CardPlanEntitlementKind.GoodsCredit,
            CategoryId = categoryId,
            InitialAmount = balanceAmount,
            RemainingAmount = balanceAmount,
            RowVersion = [1]
        });
        await db.SaveChangesAsync();

        return new RedemptionFixture(
            userClient,
            cashierClient,
            itemId,
            balanceId,
            branchId);
    }

    private static async Task<SettlementFixture> CreateSettlementFixtureAsync(
        SqlServerApiFactory factory,
        DateTimeOffset now)
    {
        using HttpClient customerClient = await CreateUserClientAsync(factory, Roles.User);
        Guid customerId = GetUserId(customerClient);
        Guid categoryId = Guid.CreateVersion7();
        Guid providerId = Guid.CreateVersion7();
        Guid branchId = Guid.CreateVersion7();
        Guid itemId = Guid.CreateVersion7();
        Guid balanceId = Guid.CreateVersion7();
        Guid redemptionId = Guid.CreateVersion7();
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var category = new Category
        {
            Id = categoryId,
            Name = $"Settlement category {categoryId:N}",
            NameAr = "فئة",
            IsActive = true
        };
        var provider = new Provider
        {
            Id = providerId,
            CategoryId = categoryId,
            Name = $"Settlement provider {providerId:N}",
            OwnerUserId = customerId,
            IsActive = true
        };
        var branch = new Branch
        {
            Id = branchId,
            ProviderId = providerId,
            Name = "Settlement branch",
            Address = "Address",
            Latitude = 0m,
            Longitude = 0m,
            IsActive = true
        };
        var card = new UserCard
        {
            UserId = customerId,
            CardPlanId = Guid.CreateVersion7(),
            CardPlanGroupId = Guid.CreateVersion7(),
            PurchasedAt = now.AddDays(-1),
            ActivatedAt = now.AddDays(-1),
            ExpiresAt = now.AddDays(10),
            Status = UserCardStatus.Active,
            PricePaid = 100m,
            PlanName = "Settlement card",
            GroupName = "Settlement group",
            GroupType = CardPlanGroupType.Group
        };
        var balance = new UserCardBalance
        {
            Id = balanceId,
            UserCard = card,
            Kind = CardPlanEntitlementKind.GoodsCredit,
            CategoryId = categoryId,
            InitialAmount = 100m,
            RemainingAmount = 90m,
            RowVersion = [1]
        };
        var redemption = new Redemption
        {
            Id = redemptionId,
            UserId = customerId,
            Branch = branch,
            Provider = provider,
            CashierUserId = customerId,
            TotalAmount = 10m,
            Status = RedemptionStatus.Completed,
            IdempotencyKey = $"settlement-{redemptionId:N}",
            CreatedAt = now,
            Lines =
            [
                new RedemptionLine
                {
                    CatalogItemId = itemId,
                    Type = CatalogItemType.Goods,
                    ItemNameSnapshot = "Settlement item",
                    Quantity = 1,
                    UnitPriceSnapshot = 10m,
                    LineTotal = 10m,
                    Allocations =
                    [
                        new RedemptionLineAllocation
                        {
                            UserCardBalance = balance,
                            AmountOrUnitsDeducted = 10m
                        }
                    ]
                }
            ]
        };
        db.Categories.Add(category);
        db.Providers.Add(provider);
        db.Branches.Add(branch);
        db.CatalogItems.Add(new CatalogItem
        {
            Id = itemId,
            ProviderId = providerId,
            Type = CatalogItemType.Goods,
            Name = "Settlement item",
            Price = 10m,
            IsActive = true
        });
        db.UserCards.Add(card);
        db.Redemptions.Add(redemption);
        await db.SaveChangesAsync();

        return new SettlementFixture(providerId, redemptionId);
    }

    private static async Task<Guid> CreatePendingCardAsync(SqlServerApiFactory factory)
    {
        using HttpClient customerClient = await CreateUserClientAsync(factory, Roles.User);
        Guid customerId = GetUserId(customerClient);
        Guid cardId = Guid.CreateVersion7();
        string entitlements = JsonSerializer.Serialize(
            new[]
            {
                new
                {
                    Kind = (int)CardPlanEntitlementKind.GoodsCredit,
                    Amount = 100m,
                    CategoryId = (Guid?)null,
                    ServiceCode = (string?)null
                }
            });

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.UserCards.Add(new UserCard
        {
            Id = cardId,
            UserId = customerId,
            CardPlanId = Guid.CreateVersion7(),
            CardPlanGroupId = Guid.CreateVersion7(),
            PurchasedAt = DateTimeOffset.UtcNow,
            Status = UserCardStatus.PendingPayment,
            PricePaid = 100m,
            PlanName = "Pending card",
            GroupName = "Pending group",
            GroupType = CardPlanGroupType.Group,
            ValidityDaysSnapshot = 30,
            EntitlementsSnapshot = entitlements
        });
        await db.SaveChangesAsync();
        return cardId;
    }

    private static async Task<ReversalFixture> CreateReversalFixtureAsync(
        SqlServerApiFactory factory)
    {
        using HttpClient customerClient = await CreateUserClientAsync(factory, Roles.User);
        Guid customerId = GetUserId(customerClient);
        Guid categoryId = Guid.CreateVersion7();
        Guid providerId = Guid.CreateVersion7();
        Guid branchId = Guid.CreateVersion7();
        Guid itemId = Guid.CreateVersion7();
        Guid balanceId = Guid.CreateVersion7();
        Guid redemptionId = Guid.CreateVersion7();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var category = new Category
        {
            Id = categoryId,
            Name = $"Reversal category {categoryId:N}",
            NameAr = "فئة",
            IsActive = true
        };
        var provider = new Provider
        {
            Id = providerId,
            CategoryId = categoryId,
            Name = $"Reversal provider {providerId:N}",
            OwnerUserId = customerId,
            IsActive = true
        };
        var branch = new Branch
        {
            Id = branchId,
            ProviderId = providerId,
            Name = "Reversal branch",
            Address = "Address",
            Latitude = 0m,
            Longitude = 0m,
            IsActive = true
        };
        var card = new UserCard
        {
            UserId = customerId,
            CardPlanId = Guid.CreateVersion7(),
            CardPlanGroupId = Guid.CreateVersion7(),
            PurchasedAt = now.AddDays(-1),
            ActivatedAt = now.AddDays(-1),
            ExpiresAt = now.AddDays(10),
            Status = UserCardStatus.Active,
            PricePaid = 100m,
            PlanName = "Reversal card",
            GroupName = "Reversal group",
            GroupType = CardPlanGroupType.Group
        };
        var balance = new UserCardBalance
        {
            Id = balanceId,
            UserCard = card,
            Kind = CardPlanEntitlementKind.GoodsCredit,
            CategoryId = categoryId,
            InitialAmount = 100m,
            RemainingAmount = 90m,
            RowVersion = [1]
        };
        var redemption = new Redemption
        {
            Id = redemptionId,
            UserId = customerId,
            Branch = branch,
            Provider = provider,
            CashierUserId = customerId,
            TotalAmount = 10m,
            Status = RedemptionStatus.Completed,
            IdempotencyKey = $"reversal-{redemptionId:N}",
            CreatedAt = now,
            Lines =
            [
                new RedemptionLine
                {
                    CatalogItemId = itemId,
                    Type = CatalogItemType.Goods,
                    ItemNameSnapshot = "Reversal item",
                    Quantity = 1,
                    UnitPriceSnapshot = 10m,
                    LineTotal = 10m,
                    Allocations =
                    [
                        new RedemptionLineAllocation
                        {
                            UserCardBalance = balance,
                            AmountOrUnitsDeducted = 10m
                        }
                    ]
                }
            ]
        };
        db.Categories.Add(category);
        db.Providers.Add(provider);
        db.Branches.Add(branch);
        db.CatalogItems.Add(new CatalogItem
        {
            Id = itemId,
            ProviderId = providerId,
            Type = CatalogItemType.Goods,
            Name = "Reversal item",
            Price = 10m,
            IsActive = true
        });
        db.UserCards.Add(card);
        db.Redemptions.Add(redemption);
        await db.SaveChangesAsync();

        return new ReversalFixture(redemptionId, balanceId);
    }

    private static async Task<CreateRedemptionTokenResponse> CreateQrAsync(
        HttpClient userClient)
    {
        HttpResponseMessage response = await userClient.PostAsync("/api/redemptions/qr", null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        CreateRedemptionTokenResponse? token =
            await response.Content.ReadFromJsonAsync<CreateRedemptionTokenResponse>(JsonOptions);
        Assert.NotNull(token);
        response.Dispose();
        return token;
    }

    private static async Task<string> DescribeResponsesAsync(
        params HttpResponseMessage[] responses)
    {
        string[] descriptions = await Task.WhenAll(responses.Select(
            async (response, index) =>
            {
                string body = await response.Content.ReadAsStringAsync();
                string code = ReadProblemDetail(body, "code");
                string title = ReadProblemDetail(body, "title");
                string detail = ReadProblemDetail(body, "detail");
                return $"call {index}: status={(int)response.StatusCode}; code={code}; " +
                       $"title={title}; detail={detail}; body={body}";
            }));
        return string.Join(" | ", descriptions);
    }

    private static string ReadProblemDetail(string body, string propertyName)
    {
        if (!body.TrimStart().StartsWith('{'))
        {
            return "<none>";
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty(propertyName, out JsonElement property)
                ? property.ToString()
                : "<none>";
        }
        catch (JsonException)
        {
            return "<invalid-json>";
        }
    }

    private static ConfirmRedemptionRequest ConfirmRequest(
        string token,
        Guid itemId,
        string idempotencyKey)
        => new(
            token,
            [new RedemptionItemRequest(itemId, 1)],
            idempotencyKey);

    private static async Task<HttpClient> CreateUserClientAsync(
        SqlServerApiFactory factory,
        string role)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AppUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        ITokenService tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();
        string email = $"sqlserver-{role.ToLowerInvariant()}-{Guid.NewGuid():N}@example.com";
        var user = new AppUser
        {
            Email = email,
            UserName = email,
            EmailConfirmed = true,
            DisplayName = "SQL Server test"
        };
        Assert.True((await users.CreateAsync(user, "UserPass1")).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        AccessToken token = tokens.CreateAccessToken(user, [role]);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token.Token);
        return client;
    }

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
        Guid ItemId,
        Guid BalanceId,
        Guid BranchId) : IDisposable
    {
        public void Dispose()
        {
            UserClient.Dispose();
            CashierClient.Dispose();
        }
    }

    private sealed record SettlementFixture(
        Guid ProviderId,
        Guid RedemptionId);

    private sealed record ReversalFixture(
        Guid RedemptionId,
        Guid BalanceId);
}
