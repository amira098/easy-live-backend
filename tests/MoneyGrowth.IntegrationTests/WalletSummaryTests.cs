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
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class WalletSummaryTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    [Fact]
    public async Task Summary_AfterBuyingCardsIncludesOnlyActiveUnexpiredBalances()
    {
        using HttpClient userClient = await CreateUserClientAsync(Roles.User);
        using HttpClient adminClient = await CreateUserClientAsync(Roles.Admin);
        Guid userId = GetUserId(userClient);
        Guid categoryId = Guid.CreateVersion7();
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Categories.Add(new Category
            {
                Id = categoryId,
                Name = "Wallet service category",
                NameAr = "فئة المحفظة",
                IsActive = true
            });
            await db.SaveChangesAsync();
        }

        var group = new CardPlanGroup
        {
            Type = CardPlanGroupType.Group,
            Name = "Al-Mostafa",
            NameAr = "المصطفى",
            IsActive = true
        };
        var plan = new CardPlan
        {
            CardPlanGroup = group,
            Name = "Mixed balance plan",
            Price = 100m,
            ValidityDays = 30,
            IsActive = true,
            Entitlements =
            [
                new CardPlanEntitlement
                {
                    Kind = CardPlanEntitlementKind.GoodsCredit,
                    Amount = 200m
                },
                new CardPlanEntitlement
                {
                    Kind = CardPlanEntitlementKind.ServiceCredit,
                    Amount = 30m
                },
                new CardPlanEntitlement
                {
                    Kind = CardPlanEntitlementKind.ServiceUnits,
                    Amount = 2m,
                    ServiceCode = "WASH"
                },
                new CardPlanEntitlement
                {
                    Kind = CardPlanEntitlementKind.ServiceUnits,
                    Amount = 2m,
                    CategoryId = categoryId,
                    ServiceCode = "WASH"
                }
            ]
        };
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.CardPlans.Add(plan);
            await db.SaveChangesAsync();
        }

        UserCardResponse firstCard = await PurchaseAndActivateAsync(
            userClient,
            adminClient,
            plan.Id);
        UserCardResponse secondCard = await PurchaseAndActivateAsync(
            userClient,
            adminClient,
            plan.Id);

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            DateTimeOffset now = DateTimeOffset.UtcNow;
            foreach (UserCardStatus status in new[]
            {
                UserCardStatus.PendingPayment,
                UserCardStatus.Cancelled,
                UserCardStatus.Expired
            })
            {
                UserCard excludedCard = CreateCard(
                    userId,
                    plan,
                    status,
                    status == UserCardStatus.Expired ? now.AddDays(-1) : now.AddDays(10));
                excludedCard.Balances =
                [
                    NewBalance(CardPlanEntitlementKind.GoodsCredit, 10_000m),
                    NewBalance(CardPlanEntitlementKind.ServiceCredit, 10_000m),
                    NewBalance(CardPlanEntitlementKind.ServiceUnits, 100m, "WASH")
                ];
                db.UserCards.Add(excludedCard);
            }

            UserCard expiredByDate = CreateCard(
                userId,
                plan,
                UserCardStatus.Active,
                now.AddSeconds(-1));
            expiredByDate.Balances =
            [
                NewBalance(CardPlanEntitlementKind.GoodsCredit, 10_000m),
                NewBalance(CardPlanEntitlementKind.ServiceCredit, 10_000m),
                NewBalance(CardPlanEntitlementKind.ServiceUnits, 100m, "WASH")
            ];
            db.UserCards.Add(expiredByDate);
            await db.SaveChangesAsync();
        }

        HttpResponseMessage summaryResponse =
            await userClient.GetAsync("/api/wallet/summary");
        string summaryBody = await summaryResponse.Content.ReadAsStringAsync();
        WalletSummaryResponse? summary =
            JsonSerializer.Deserialize<WalletSummaryResponse>(summaryBody, JsonOptions);

        Assert.True(summaryResponse.StatusCode == HttpStatusCode.OK, summaryBody);
        Assert.NotNull(summary);
        Assert.Equal(400m, summary.GoodsBalance);
        Assert.Equal(60m, summary.ServiceBalance);
        Assert.Equal(new[] { firstCard.Id, secondCard.Id }.Order(), summary.GoodsCardBreakdown
            .Select(card => card.CardId).Order());
        Assert.Equal(new[] { 200m, 200m }, summary.GoodsCardBreakdown
            .Select(card => card.RemainingAmount).Order());
        Assert.Equal(2, summary.ServiceCardBreakdown.Count);
        Assert.Equal(new[] { 30m, 30m }, summary.ServiceCardBreakdown
            .Select(card => card.RemainingAmount).Order());

        Assert.Equal(2, summary.ServiceUnits.Count);
        Assert.All(summary.ServiceUnits, units =>
        {
            Assert.Equal("WASH", units.ServiceCode);
            Assert.Equal(4m, units.Units);
            Assert.Equal(2, units.CardBreakdown.Count);
        });
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Guid[] purchasedCardIds = [firstCard.Id, secondCard.Id];
            decimal expectedGoodsBalance = await db.UserCardBalances
                .Where(balance => purchasedCardIds.Contains(balance.UserCardId) &&
                    balance.Kind == CardPlanEntitlementKind.GoodsCredit)
                .SumAsync(balance => balance.RemainingAmount);
            decimal expectedServiceBalance = await db.UserCardBalances
                .Where(balance => purchasedCardIds.Contains(balance.UserCardId) &&
                    balance.Kind == CardPlanEntitlementKind.ServiceCredit)
                .SumAsync(balance => balance.RemainingAmount);
            decimal expectedServiceUnits = await db.UserCardBalances
                .Where(balance => purchasedCardIds.Contains(balance.UserCardId) &&
                    balance.Kind == CardPlanEntitlementKind.ServiceUnits)
                .SumAsync(balance => balance.RemainingAmount);
            Assert.Equal(expectedGoodsBalance, summary.GoodsBalance);
            Assert.Equal(expectedServiceBalance, summary.ServiceBalance);
            Assert.Equal(expectedServiceUnits, summary.ServiceUnits.Sum(item => item.Units));
        }
        Assert.Equal(
            summary.GoodsCardBreakdown.Min(card => card.ExpiresAt),
            summary.GoodsNextExpiry);
        Assert.Equal(
            summary.ServiceCardBreakdown.Min(card => card.ExpiresAt),
            summary.ServiceNextExpiry);
    }

    private async Task<UserCardResponse> PurchaseAndActivateAsync(
        HttpClient userClient,
        HttpClient adminClient,
        Guid planId)
    {
        HttpResponseMessage purchased = await userClient.PostAsJsonAsync(
            "/api/cards/purchase",
            new PurchaseCardRequest(planId));
        Assert.Equal(HttpStatusCode.Created, purchased.StatusCode);
        UserCardResponse card =
            (await purchased.Content.ReadFromJsonAsync<UserCardResponse>(JsonOptions))!;

        HttpResponseMessage activated = await adminClient.PostAsync(
            $"/api/admin/cards/{card.Id}/activate",
            null);
        Assert.Equal(HttpStatusCode.OK, activated.StatusCode);

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        UserCard stored = await db.UserCards
            .AsNoTracking()
            .Include(item => item.Balances)
            .SingleAsync(item => item.Id == card.Id);
        Assert.Equal(200m, stored.Balances
            .Where(balance => balance.Kind == CardPlanEntitlementKind.GoodsCredit)
            .Sum(balance => balance.RemainingAmount));
        Assert.Equal(30m, stored.Balances
            .Where(balance => balance.Kind == CardPlanEntitlementKind.ServiceCredit)
            .Sum(balance => balance.RemainingAmount));
        Assert.Equal(4m, stored.Balances
            .Where(balance => balance.Kind == CardPlanEntitlementKind.ServiceUnits)
            .Sum(balance => balance.RemainingAmount));
        return card;
    }

    private async Task<HttpClient> CreateUserClientAsync(string role)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AppUser> users =
            scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        ITokenService tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();
        string email = $"wallet-{role.ToLowerInvariant()}-{Guid.NewGuid():N}@example.com";
        var user = new AppUser
        {
            Email = email,
            UserName = email,
            EmailConfirmed = true
        };
        Assert.True((await users.CreateAsync(user, "WalletPass1")).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            tokens.CreateAccessToken(user, [role]).Token);
        return client;
    }

    private static UserCard CreateCard(
        Guid userId,
        CardPlan plan,
        UserCardStatus status,
        DateTimeOffset expiresAt)
        => new()
        {
            UserId = userId,
            CardPlanId = plan.Id,
            CardPlanGroupId = plan.CardPlanGroupId,
            PurchasedAt = DateTimeOffset.UtcNow.AddDays(-1),
            ActivatedAt = status == UserCardStatus.Active ? DateTimeOffset.UtcNow.AddDays(-1) : null,
            ExpiresAt = expiresAt,
            Status = status,
            PricePaid = plan.Price,
            PlanName = plan.Name,
            GroupName = plan.CardPlanGroup.Name,
            GroupType = plan.CardPlanGroup.Type
        };

    private static UserCardBalance NewBalance(
        CardPlanEntitlementKind kind,
        decimal amount,
        string? serviceCode = null)
        => new()
        {
            Kind = kind,
            ServiceCode = serviceCode,
            InitialAmount = amount,
            RemainingAmount = amount
        };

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
}
