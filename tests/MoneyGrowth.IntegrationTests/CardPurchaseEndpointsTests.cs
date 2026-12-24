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
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class CardPurchaseEndpointsTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    [Fact]
    public async Task Snapshot_IsUnaffectedByPlanEditAndDeactivation()
    {
        using HttpClient userClient = await CreateUserClientAsync();
        using HttpClient adminClient = await CreateAdminClientAsync();

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        CardPlan plan = await CreateActivePlanAsync(db);

        HttpResponseMessage purchase = await userClient.PostAsJsonAsync(
            "/api/cards/purchase",
            new PurchaseCardRequest(plan.Id));
        Assert.Equal(HttpStatusCode.Created, purchase.StatusCode);
        UserCardResponse card =
            (await purchase.Content.ReadFromJsonAsync<UserCardResponse>(JsonOptions))!;

        plan.Name = "Changed Plan";
        plan.IsActive = false;
        plan.Entitlements.First().Amount = 999m;
        await db.SaveChangesAsync();

        HttpResponseMessage activate = await adminClient.PostAsync(
            $"/api/admin/cards/{card.Id}/activate",
            null);
        Assert.Equal(HttpStatusCode.OK, activate.StatusCode);

        HttpResponseMessage myCards = await userClient.GetAsync("/api/cards/my");
        IReadOnlyList<UserCardResponse>? cards =
            await myCards.Content.ReadFromJsonAsync<IReadOnlyList<UserCardResponse>>(JsonOptions);
        UserCardResponse owned = cards!.Single(item => item.Id == card.Id);

        Assert.Equal("Snapshot Silver", owned.PlanName);
        Assert.Equal(UserCardStatus.Active, owned.Status);
        Assert.Equal(500m, owned.Balances.Single().InitialAmount);
    }

    [Fact]
    public async Task DoubleActivation_IsIdempotent()
    {
        using HttpClient userClient = await CreateUserClientAsync();
        using HttpClient adminClient = await CreateAdminClientAsync();
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        CardPlan plan = await CreateActivePlanAsync(db);

        UserCardResponse card = await PurchaseAsync(userClient, plan.Id);

        Assert.Equal(HttpStatusCode.OK,
            (await adminClient.PostAsync($"/api/admin/cards/{card.Id}/activate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await adminClient.PostAsync($"/api/admin/cards/{card.Id}/activate", null)).StatusCode);

        int balanceCount = await db.UserCardBalances.CountAsync(
            balance => balance.UserCardId == card.Id);
        Assert.Equal(1, balanceCount);
    }

    [Fact]
    public async Task ActivationAndNotification_RollBackTogetherWhenNotificationInsertFails()
    {
        using HttpClient userClient = await CreateUserClientAsync();
        using HttpClient adminClient = await CreateAdminClientAsync();
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        CardPlan plan = await CreateActivePlanAsync(db);
        UserCardResponse card = await PurchaseAsync(userClient, plan.Id);

        await db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER FailNotificationInsert BEFORE INSERT ON Notifications " +
            "BEGIN SELECT RAISE(ABORT, 'notification insert failed'); END;");

        try
        {
            HttpResponseMessage activation = await adminClient.PostAsync(
                $"/api/admin/cards/{card.Id}/activate",
                null);

            Assert.Equal(HttpStatusCode.InternalServerError, activation.StatusCode);
            UserCard persisted = await db.UserCards
                .AsNoTracking()
                .SingleAsync(item => item.Id == card.Id);
            Assert.Equal(UserCardStatus.PendingPayment, persisted.Status);
            Assert.Empty(await db.UserCardBalances
                .AsNoTracking()
                .Where(balance => balance.UserCardId == card.Id)
                .ToListAsync());
            Assert.False(await db.AdminAuditLogs
                .AsNoTracking()
                .AnyAsync(log => log.EntityId == card.Id && log.Action == "CardActivated"));
            Assert.False(await db.Notifications
                .AsNoTracking()
                .AnyAsync(notification => notification.UserId == card.UserId));
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER IF EXISTS FailNotificationInsert;");
        }
    }

    [Fact]
    public async Task InactivePlanPurchase_IsRejected()
    {
        using HttpClient userClient = await CreateUserClientAsync();
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        CardPlan plan = await CreateActivePlanAsync(db);
        plan.IsActive = false;
        await db.SaveChangesAsync();

        HttpResponseMessage response = await userClient.PostAsJsonAsync(
            "/api/cards/purchase",
            new PurchaseCardRequest(plan.Id));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AdjustmentBelowZero_IsRejectedAndLedgerMatchesBalance()
    {
        using HttpClient userClient = await CreateUserClientAsync();
        using HttpClient adminClient = await CreateAdminClientAsync();
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        CardPlan plan = await CreateActivePlanAsync(db);

        UserCardResponse card = await PurchaseAsync(userClient, plan.Id);
        await adminClient.PostAsync($"/api/admin/cards/{card.Id}/activate", null);

        Guid balanceId = await db.UserCardBalances
            .Where(balance => balance.UserCardId == card.Id)
            .Select(balance => balance.Id)
            .SingleAsync();

        HttpResponseMessage rejected = await adminClient.PostAsJsonAsync(
            $"/api/admin/balances/{balanceId}/adjust",
            new AdjustBalanceRequest(-501m, "Too large"));
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);

        HttpResponseMessage accepted = await adminClient.PostAsJsonAsync(
            $"/api/admin/balances/{balanceId}/adjust",
            new AdjustBalanceRequest(-50m, "Refund"));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

        UserCardBalance balance = await db.UserCardBalances
            .SingleAsync(item => item.Id == balanceId);
        LedgerEntry latest = (await db.LedgerEntries
            .Where(entry => entry.UserCardBalanceId == balanceId)
            .ToListAsync())
            .OrderByDescending(entry => entry.CreatedAt)
            .First();

        Assert.Equal(450m, balance.RemainingAmount);
        Assert.Equal(balance.RemainingAmount, latest.BalanceAfter);
    }

    [Fact]
    public async Task UserCanOnlySeeOwnCardsAndLedger()
    {
        using HttpClient firstUser = await CreateUserClientAsync();
        using HttpClient secondUser = await CreateUserClientAsync();
        using HttpClient adminClient = await CreateAdminClientAsync();
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        CardPlan plan = await CreateActivePlanAsync(db);

        UserCardResponse firstCard = await PurchaseAsync(firstUser, plan.Id);
        UserCardResponse secondCard = await PurchaseAsync(secondUser, plan.Id);
        await adminClient.PostAsync($"/api/admin/cards/{firstCard.Id}/activate", null);
        await adminClient.PostAsync($"/api/admin/cards/{secondCard.Id}/activate", null);

        IReadOnlyList<UserCardResponse>? firstCards =
            await (await firstUser.GetAsync("/api/cards/my"))
                .Content.ReadFromJsonAsync<IReadOnlyList<UserCardResponse>>(JsonOptions);
        Assert.Contains(firstCards!, card => card.Id == firstCard.Id);
        Assert.DoesNotContain(firstCards!, card => card.Id == secondCard.Id);

        HttpResponseMessage ledger = await firstUser.GetAsync(
            $"/api/wallet/transactions?cardId={secondCard.Id}");
        var transactions = await ledger.Content.ReadFromJsonAsync<
            PagedResultResponse<LedgerEntryResponse>>(JsonOptions);
        Assert.NotNull(transactions);
        Assert.Empty(transactions.Items);
    }

    private async Task<UserCardResponse> PurchaseAsync(HttpClient client, Guid planId)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/cards/purchase",
            new PurchaseCardRequest(planId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<UserCardResponse>(JsonOptions))!;
    }

    private async Task<CardPlan> CreateActivePlanAsync(AppDbContext db)
    {
        var group = new CardPlanGroup
        {
            Type = CardPlanGroupType.Group,
            Name = "Snapshot Group",
            NameAr = "مجموعة",
            IsActive = true,
            SortOrder = 1
        };
        db.CardPlanGroups.Add(group);
        await db.SaveChangesAsync();

        var plan = new CardPlan
        {
            CardPlanGroupId = group.Id,
            Name = "Snapshot Silver",
            Price = 100m,
            ValidityDays = 30,
            IsActive = true,
            SortOrder = 1
        };
        db.CardPlans.Add(plan);
        await db.SaveChangesAsync();

        db.CardPlanEntitlements.Add(new CardPlanEntitlement
        {
            CardPlanId = plan.Id,
            Kind = CardPlanEntitlementKind.GoodsCredit,
            Amount = 500m,
            CategoryId = null,
            ServiceCode = null
        });
        await db.SaveChangesAsync();

        await db.Entry(plan).Collection(item => item.Entitlements).LoadAsync();
        return plan;
    }

    private async Task<HttpClient> CreateUserClientAsync()
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AppUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        ITokenService tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();

        string email = $"phase4-user-{Guid.NewGuid():N}@example.com";
        var user = new AppUser
        {
            Email = email,
            UserName = email,
            EmailConfirmed = true
        };
        Assert.True((await users.CreateAsync(user, "UserPass1")).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, Roles.User)).Succeeded);
        AccessToken token = tokens.CreateAccessToken(user, [Roles.User]);

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token.Token);
        return client;
    }

    private async Task<HttpClient> CreateAdminClientAsync()
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AppUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        ITokenService tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();

        string email = $"phase4-admin-{Guid.NewGuid():N}@example.com";
        var admin = new AppUser
        {
            Email = email,
            UserName = email,
            EmailConfirmed = true
        };
        Assert.True((await users.CreateAsync(admin, "AdminPass1")).Succeeded);
        Assert.True((await users.AddToRoleAsync(admin, Roles.Admin)).Succeeded);
        AccessToken token = tokens.CreateAccessToken(admin, [Roles.Admin]);

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token.Token);
        return client;
    }

    private sealed record PagedResultResponse<T>(
        IReadOnlyList<T> Items,
        int Page,
        int PageSize,
        int TotalCount);
}
