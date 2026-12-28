using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Pagination;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.Settlements;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class SettlementAndReversalTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    [Fact]
    public async Task ProviderPortal_ReturnsOnlyItsOwnTransactionsAndDisplayName()
    {
        using SettlementFixture first = await CreateFixtureAsync();
        using SettlementFixture other = await CreateFixtureAsync();

        HttpResponseMessage response = await first.ProviderClient.GetAsync("/api/provider/transactions");
        PagedResult<ProviderTransactionResponse>? result =
            await response.Content.ReadFromJsonAsync<PagedResult<ProviderTransactionResponse>>(JsonOptions);
        string json = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(result);
        Assert.Single(result.Items);
        Assert.Equal(first.RedemptionId, result.Items[0].Id);
        Assert.Equal("Customer Display", result.Items[0].CustomerDisplayName);
        Assert.DoesNotContain(other.RedemptionId.ToString(), json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CustomerEmail", json, StringComparison.OrdinalIgnoreCase);

        ProviderDashboardResponse? dashboard = await (
                await first.ProviderClient.GetAsync("/api/provider/dashboard"))
            .Content.ReadFromJsonAsync<ProviderDashboardResponse>(JsonOptions);
        Assert.NotNull(dashboard);
        Assert.Equal(1, dashboard.Today.Count);
        Assert.Equal(20m, dashboard.Today.GrossAmount);
    }

    [Fact]
    public async Task ProviderPortal_HidesDraftSettlementsUntilApproved()
    {
        using SettlementFixture fixture = await CreateFixtureAsync();
        DateOnly today = CairoPeriodResolver.CairoDate(DateTimeOffset.UtcNow);
        SettlementResponse draft = await GenerateSettlementAsync(fixture, today);

        HttpResponseMessage draftListResponse =
            await fixture.ProviderClient.GetAsync("/api/provider/settlements");
        PagedResult<SettlementResponse>? draftList =
            await draftListResponse.Content.ReadFromJsonAsync<PagedResult<SettlementResponse>>(JsonOptions);
        HttpResponseMessage draftDetails = await fixture.ProviderClient.GetAsync(
            $"/api/provider/settlements/{draft.Id}");

        Assert.Equal(HttpStatusCode.OK, draftListResponse.StatusCode);
        Assert.NotNull(draftList);
        Assert.Empty(draftList.Items);
        Assert.Equal(HttpStatusCode.NotFound, draftDetails.StatusCode);

        HttpResponseMessage approve = await fixture.AdminClient.PostAsync(
            $"/api/admin/settlements/{draft.Id}/approve",
            null);
        HttpResponseMessage approvedListResponse =
            await fixture.ProviderClient.GetAsync("/api/provider/settlements");
        PagedResult<SettlementResponse>? approvedList =
            await approvedListResponse.Content.ReadFromJsonAsync<PagedResult<SettlementResponse>>(JsonOptions);

        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        Assert.NotNull(approvedList);
        Assert.Contains(approvedList.Items, settlement => settlement.Id == draft.Id);
    }

    [Fact]
    public async Task SettlementGeneration_RejectsOverlapAndInvalidTransition_AndExportsCsv()
    {
        using SettlementFixture fixture = await CreateFixtureAsync();
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Provider provider = await db.Providers.SingleAsync(item => item.Id == fixture.ProviderId);
            provider.Name = "=HYPERLINK(\"https://example.test\",\"unsafe\")";
            await db.SaveChangesAsync();
        }

        DateOnly today = CairoPeriodResolver.CairoDate(DateTimeOffset.UtcNow);
        var request = new GenerateSettlementRequest(fixture.ProviderId, today, today);

        HttpResponseMessage generated = await fixture.AdminClient.PostAsJsonAsync(
            "/api/admin/settlements/generate",
            request);
        SettlementResponse settlement =
            (await generated.Content.ReadFromJsonAsync<SettlementResponse>(JsonOptions))!;
        HttpResponseMessage overlapping = await fixture.AdminClient.PostAsJsonAsync(
            "/api/admin/settlements/generate",
            request);
        HttpResponseMessage invalidTransition = await fixture.AdminClient.PostAsync(
            $"/api/admin/settlements/{settlement.Id}/pay",
            JsonContent.Create(new PaySettlementRequest("not-approved")));
        HttpResponseMessage export = await fixture.AdminClient.GetAsync(
            $"/api/admin/settlements/{settlement.Id}/export");
        byte[] csv = await export.Content.ReadAsByteArrayAsync();
        string csvText = Encoding.UTF8.GetString(csv, 3, csv.Length - 3);

        Assert.True(
            generated.StatusCode == HttpStatusCode.Created,
            await generated.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, overlapping.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, invalidTransition.StatusCode);
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, csv[..3]);
        Assert.Contains(fixture.RedemptionId.ToString(), csvText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            "\"'=HYPERLINK(\"\"https://example.test\"\",\"\"unsafe\"\")\"",
            csvText,
            StringComparison.Ordinal);
        Assert.Contains("Redemption", csvText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReversingPaidRedemption_RestoresBalanceAndCreatesOneFutureAdjustment()
    {
        using SettlementFixture fixture = await CreateFixtureAsync();
        DateOnly today = CairoPeriodResolver.CairoDate(DateTimeOffset.UtcNow);
        SettlementResponse original = await GenerateSettlementAsync(fixture, today);
        Assert.Equal(HttpStatusCode.OK,
            (await fixture.AdminClient.PostAsync(
                $"/api/admin/settlements/{original.Id}/approve",
                null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await fixture.AdminClient.PostAsJsonAsync(
                $"/api/admin/settlements/{original.Id}/pay",
                new PaySettlementRequest("bank-ref-123"))).StatusCode);

        HttpResponseMessage reversal = await fixture.AdminClient.PostAsJsonAsync(
            $"/api/admin/redemptions/{fixture.RedemptionId}/reverse",
            new ReverseRedemptionRequest("Customer service correction"));
        ReverseRedemptionResponse? reversalResult =
            await reversal.Content.ReadFromJsonAsync<ReverseRedemptionResponse>(JsonOptions);
        HttpResponseMessage repeatedReversal = await fixture.AdminClient.PostAsJsonAsync(
            $"/api/admin/redemptions/{fixture.RedemptionId}/reverse",
            new ReverseRedemptionRequest("Duplicate request"));

        Assert.Equal(HttpStatusCode.OK, reversal.StatusCode);
        Assert.NotNull(reversalResult);
        Assert.True(reversalResult.CreatesSettlementAdjustment);
        Assert.Equal(HttpStatusCode.Conflict, repeatedReversal.StatusCode);

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            UserCardBalance balance = await db.UserCardBalances
                .SingleAsync(item => item.Id == fixture.BalanceId);
            LedgerEntry refund = await db.LedgerEntries
                .SingleAsync(entry => entry.ReferenceType == "RedemptionReversal" &&
                    entry.ReferenceId == fixture.RedemptionId);
            Redemption redemption = await db.Redemptions
                .SingleAsync(item => item.Id == fixture.RedemptionId);

            Assert.Equal(100m, balance.RemainingAmount);
            Assert.Equal(20m, refund.Amount);
            Assert.Equal(balance.RemainingAmount, refund.BalanceAfter);
            Assert.Equal(RedemptionStatus.Reversed, redemption.Status);
            Assert.Equal("Customer service correction", redemption.ReversalReason);
        }

        SettlementResponse adjustmentSettlement =
            await GenerateSettlementAsync(fixture, today.AddDays(1));
        SettlementLineResponse adjustment = Assert.Single(adjustmentSettlement.ReversalAdjustments);
        Assert.Equal(fixture.RedemptionId, adjustment.RedemptionId);
        Assert.Equal(-20m, adjustment.Amount);
        Assert.Equal(-2m, adjustment.CommissionAmount);
        Assert.Equal(-18m, adjustment.NetAmount);

        SettlementResponse followingSettlement =
            await GenerateSettlementAsync(fixture, today.AddDays(2));
        Assert.Empty(followingSettlement.ReversalAdjustments);
    }

    [Fact]
    public async Task ReversingRedemptionInDraft_RemovesLineAndRecalculatesTotals()
    {
        using SettlementFixture fixture = await CreateFixtureAsync();
        DateOnly today = CairoPeriodResolver.CairoDate(DateTimeOffset.UtcNow);
        SettlementResponse draft = await GenerateSettlementAsync(fixture, today);

        HttpResponseMessage reversal = await fixture.AdminClient.PostAsJsonAsync(
            $"/api/admin/redemptions/{fixture.RedemptionId}/reverse",
            new ReverseRedemptionRequest("Draft settlement correction"));
        ReverseRedemptionResponse? result =
            await reversal.Content.ReadFromJsonAsync<ReverseRedemptionResponse>(JsonOptions);

        Assert.Equal(HttpStatusCode.OK, reversal.StatusCode);
        Assert.NotNull(result);
        Assert.False(result.CreatesSettlementAdjustment);

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Settlement stored = await db.Settlements
            .Include(item => item.Lines)
            .SingleAsync(item => item.Id == draft.Id);
        Assert.Equal(0m, stored.GrossAmount);
        Assert.Equal(0m, stored.CommissionAmount);
        Assert.Equal(0m, stored.NetAmount);
        Assert.Empty(stored.Lines);
    }

    [Fact]
    public async Task ReversingRedemptionForCancelledCard_DoesNotRestoreBalance()
    {
        using SettlementFixture fixture = await CreateFixtureAsync(cardStatus: UserCardStatus.Cancelled);

        HttpResponseMessage response = await fixture.AdminClient.PostAsJsonAsync(
            $"/api/admin/redemptions/{fixture.RedemptionId}/reverse",
            new ReverseRedemptionRequest("Cancelled card correction"));
        ReverseRedemptionResponse? result =
            await response.Content.ReadFromJsonAsync<ReverseRedemptionResponse>(JsonOptions);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(result);
        Assert.Contains(result.Allocations, allocation => !allocation.Restored);
        Assert.Contains("cancelled cards", result.ReversalNotes, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0m, await GetBalanceAsync(fixture.BalanceId));

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.LedgerEntries.AnyAsync(entry =>
            entry.ReferenceType == "RedemptionReversal" &&
            entry.ReferenceId == fixture.RedemptionId));
    }

    private async Task<SettlementResponse> GenerateSettlementAsync(
        SettlementFixture fixture,
        DateOnly date)
    {
        HttpResponseMessage response = await fixture.AdminClient.PostAsJsonAsync(
            "/api/admin/settlements/generate",
            new GenerateSettlementRequest(fixture.ProviderId, date, date));
        Assert.True(
            response.StatusCode == HttpStatusCode.Created,
            await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<SettlementResponse>(JsonOptions))!;
    }

    private async Task<SettlementFixture> CreateFixtureAsync(
        UserCardStatus cardStatus = UserCardStatus.Active)
    {
        HttpClient adminClient = await CreateUserClientAsync(Roles.Admin, "Admin");
        HttpClient providerClient = await CreateUserClientAsync(Roles.Provider, "Provider owner");
        HttpClient customerClient = await CreateUserClientAsync(Roles.User, "Customer Display");
        Guid providerId = Guid.CreateVersion7();
        Guid branchId = Guid.CreateVersion7();
        Guid categoryId = Guid.CreateVersion7();
        Guid catalogItemId = Guid.CreateVersion7();
        Guid balanceId = Guid.CreateVersion7();
        Guid redemptionId = Guid.CreateVersion7();
        Guid providerOwnerId = GetUserId(providerClient);
        Guid customerId = GetUserId(customerClient);

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var provider = new Provider
        {
            Id = providerId,
            CategoryId = categoryId,
            Name = $"Phase 6 Provider {providerId:N}",
            OwnerUserId = providerOwnerId,
            CommissionPercent = 25m,
            IsActive = true
        };
        var branch = new Branch
        {
            Id = branchId,
            ProviderId = providerId,
            Name = "Settlement Branch",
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
            PurchasedAt = DateTimeOffset.UtcNow.AddDays(-1),
            ActivatedAt = DateTimeOffset.UtcNow.AddDays(-1),
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(30),
            Status = cardStatus,
            PricePaid = 100m,
            PlanName = "Snapshot",
            GroupName = "Snapshot group",
            GroupType = CardPlanGroupType.Group
        };
        var balance = new UserCardBalance
        {
            Id = balanceId,
            UserCard = card,
            Kind = CardPlanEntitlementKind.GoodsCredit,
            InitialAmount = 100m,
            RemainingAmount = cardStatus == UserCardStatus.Cancelled ? 0m : 80m
        };
        var redemption = new Redemption
        {
            Id = redemptionId,
            UserId = customerId,
            Branch = branch,
            Provider = provider,
            CashierUserId = providerOwnerId,
            TotalAmount = 20m,
            CommissionPercentSnapshot = 10m,
            IdempotencyKey = $"phase6-{redemptionId:N}",
            Status = RedemptionStatus.Completed,
            CreatedAt = DateTimeOffset.UtcNow,
            Lines =
            [
                new RedemptionLine
                {
                    CatalogItemId = catalogItemId,
                    ItemNameSnapshot = "Test service",
                    Type = CatalogItemType.Goods,
                    Quantity = 2,
                    UnitPriceSnapshot = 10m,
                    LineTotal = 20m,
                    Allocations =
                    [
                        new RedemptionLineAllocation
                        {
                            UserCardBalance = balance,
                            AmountOrUnitsDeducted = 20m
                        }
                    ]
                }
            ]
        };
        db.Categories.Add(new Category
        {
            Id = categoryId,
            Name = $"Phase 6 category {categoryId:N}",
            NameAr = "فئة",
            IsActive = true
        });
        db.Providers.Add(provider);
        db.Branches.Add(branch);
        db.CatalogItems.Add(new CatalogItem
        {
            Id = catalogItemId,
            ProviderId = providerId,
            Type = CatalogItemType.Goods,
            Name = $"Phase 6 item {catalogItemId:N}",
            Price = 10m,
            IsActive = true
        });
        db.UserCards.Add(card);
        db.Redemptions.Add(redemption);
        await db.SaveChangesAsync();

        customerClient.Dispose();
        return new SettlementFixture(
            adminClient,
            providerClient,
            providerId,
            redemptionId,
            balanceId);
    }

    private async Task<decimal> GetBalanceAsync(Guid balanceId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.UserCardBalances
            .Where(balance => balance.Id == balanceId)
            .Select(balance => balance.RemainingAmount)
            .SingleAsync();
    }

    private async Task<HttpClient> CreateUserClientAsync(string role, string displayName)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AppUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        ITokenService tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
        string email = $"phase6-{role.ToLowerInvariant()}-{Guid.NewGuid():N}@example.com";
        var user = new AppUser
        {
            Email = email,
            UserName = email,
            DisplayName = displayName,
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

    private sealed record SettlementFixture(
        HttpClient AdminClient,
        HttpClient ProviderClient,
        Guid ProviderId,
        Guid RedemptionId,
        Guid BalanceId) : IDisposable
    {
        public void Dispose()
        {
            AdminClient.Dispose();
            ProviderClient.Dispose();
        }
    }
}
