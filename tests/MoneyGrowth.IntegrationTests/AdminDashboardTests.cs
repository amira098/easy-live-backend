using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.AdminDashboard;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

public sealed class AdminDashboardTests
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    [Fact]
    public async Task AdminDashboard_SeparatesLiabilityKindsAndExcludesCancelledAndReversedData()
    {
        using var factory = new ApiFactory();
        using HttpClient adminClient = await CreateClientAsync(factory, Roles.Admin);
        Guid adminId = GetUserId(adminClient);
        Guid userId;
        Guid primaryProviderId;
        Guid primaryCategoryId;
        Guid primaryPlanId;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateOnly today = MoneyGrowth.Api.Features.Settlements.CairoPeriodResolver.CairoDate(now);

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            userId = await CreateUserAsync(scope.ServiceProvider, Roles.User);

            var category = new Category { Name = $"Phase 7 {Guid.NewGuid():N}", NameAr = "مرحلة 7", SortOrder = 1 };
            db.Categories.Add(category);
            await db.SaveChangesAsync();
            primaryCategoryId = category.Id;

            var provider = new Provider
            {
                CategoryId = category.Id,
                Name = $"Provider {Guid.NewGuid():N}",
                OwnerUserId = adminId,
                IsActive = true
            };
            var branch = new Branch
            {
                ProviderId = provider.Id,
                Name = "Main",
                Address = "Cairo",
                IsActive = true
            };
            var group = new CardPlanGroup
            {
                Type = CardPlanGroupType.Category,
                CategoryId = category.Id,
                Name = "Dynamic group",
                NameAr = "مجموعة",
                IsActive = true
            };
            db.AddRange(provider, branch, group);
            await db.SaveChangesAsync();
            primaryProviderId = provider.Id;

            var plan = new CardPlan
            {
                CardPlanGroupId = group.Id,
                Name = $"Dynamic plan {Guid.NewGuid():N}",
                Price = 100m,
                IsActive = true
            };
            db.CardPlans.Add(plan);
            await db.SaveChangesAsync();
            primaryPlanId = plan.Id;

            var secondCategory = new Category
            {
                Name = $"Phase 7 second {Guid.NewGuid():N}",
                NameAr = "فئة ثانية",
                SortOrder = 2
            };
            db.Categories.Add(secondCategory);
            await db.SaveChangesAsync();
            var secondProvider = new Provider
            {
                CategoryId = secondCategory.Id,
                Name = $"Provider second {Guid.NewGuid():N}",
                OwnerUserId = adminId,
                IsActive = true
            };
            var secondBranch = new Branch
            {
                ProviderId = secondProvider.Id,
                Name = "Second branch",
                Address = "Cairo",
                IsActive = true
            };
            var secondGroup = new CardPlanGroup
            {
                Type = CardPlanGroupType.Category,
                CategoryId = secondCategory.Id,
                Name = "Second group",
                NameAr = "مجموعة ثانية",
                IsActive = true
            };
            db.AddRange(secondProvider, secondBranch, secondGroup);
            await db.SaveChangesAsync();
            var secondPlan = new CardPlan
            {
                CardPlanGroupId = secondGroup.Id,
                Name = $"Second plan {Guid.NewGuid():N}",
                Price = 50m,
                IsActive = true
            };
            db.CardPlans.Add(secondPlan);
            await db.SaveChangesAsync();

            UserCard active = NewCard(userId, plan, group, category, now, UserCardStatus.Active, 100m,
                now.AddDays(15));
            UserCard expired = NewCard(userId, plan, group, category, now, UserCardStatus.Expired, 100m,
                now.AddDays(-1));
            UserCard cancelled = NewCard(userId, plan, group, category, now, UserCardStatus.Cancelled, 100m,
                now.AddDays(15));
            UserCard secondActive = NewCard(
                userId,
                secondPlan,
                secondGroup,
                secondCategory,
                now,
                UserCardStatus.Active,
                50m,
                now.AddDays(20));
            db.UserCards.AddRange(active, expired, cancelled, secondActive);
            await db.SaveChangesAsync();

            UserCardBalance cancelledBalance =
                NewBalance(cancelled, CardPlanEntitlementKind.GoodsCredit, 77m);
            db.UserCardBalances.AddRange(
                NewBalance(active, CardPlanEntitlementKind.GoodsCredit, 12m),
                NewBalance(active, CardPlanEntitlementKind.ServiceCredit, 4m),
                NewBalance(active, CardPlanEntitlementKind.ServiceUnits, 3m),
                NewBalance(expired, CardPlanEntitlementKind.GoodsCredit, 99m),
                cancelledBalance);

            var redeemedItem = new CatalogItem
            {
                ProviderId = provider.Id,
                Type = CatalogItemType.Goods,
                Name = "Completed redemption item",
                Price = 25m,
                IsActive = true
            };
            db.CatalogItems.Add(redeemedItem);
            var completedRedemption = new Redemption
            {
                UserId = userId,
                BranchId = branch.Id,
                ProviderId = provider.Id,
                CashierUserId = adminId,
                TotalAmount = 25m,
                Status = RedemptionStatus.Completed,
                IdempotencyKey = $"completed-{Guid.NewGuid():N}",
                Lines =
                [
                    new RedemptionLine
                    {
                        CatalogItemId = redeemedItem.Id,
                        Type = CatalogItemType.Goods,
                        ItemNameSnapshot = redeemedItem.Name,
                        Quantity = 1,
                        UnitPriceSnapshot = 25m,
                        LineTotal = 25m,
                        Allocations =
                        [
                            new RedemptionLineAllocation
                            {
                                UserCardBalance = cancelledBalance,
                                AmountOrUnitsDeducted = 25m
                            }
                        ]
                    }
                ]
            };
            db.Redemptions.AddRange(
                completedRedemption,
                new Redemption
                {
                    UserId = userId,
                    BranchId = secondBranch.Id,
                    ProviderId = secondProvider.Id,
                    CashierUserId = adminId,
                    TotalAmount = 10m,
                    Status = RedemptionStatus.Completed,
                    IdempotencyKey = $"second-completed-{Guid.NewGuid():N}"
                },
                new Redemption
                {
                    UserId = userId,
                    BranchId = branch.Id,
                    ProviderId = provider.Id,
                    CashierUserId = adminId,
                    TotalAmount = 90m,
                    Status = RedemptionStatus.Reversed,
                    IdempotencyKey = $"reversed-{Guid.NewGuid():N}"
                });
            await db.SaveChangesAsync();
        }

        using HttpResponseMessage response = await adminClient.GetAsync(
            $"/api/admin/dashboard?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}");
        Assert.True(
            response.StatusCode == HttpStatusCode.OK,
            await response.Content.ReadAsStringAsync());
        AdminDashboardResponse dashboard =
            (await response.Content.ReadFromJsonAsync<AdminDashboardResponse>(JsonOptions))!;

        Assert.Equal(3, dashboard.ActivatedCardsSold);
        Assert.Equal(250m, dashboard.Revenue);
        Assert.Equal(2, dashboard.RedemptionCount);
        Assert.Equal(35m, dashboard.TotalRedeemedValue);
        Assert.Equal(2, dashboard.ActiveProviders);
        Assert.Equal(1, dashboard.CardsExpiringInNext30Days);
        Assert.Equal(25m, dashboard.RedeemedFromCancelledCards);
        Assert.Equal("RedeemedValue", dashboard.TopProviders.Metric);
        Assert.Equal(35m, dashboard.TopProviders.Total);
        Assert.Equal(primaryProviderId, dashboard.TopProviders.Items[0].ProviderId);
        Assert.Equal(25m, dashboard.TopProviders.Items[0].RedeemedValue);
        Assert.Equal("RedeemedValue", dashboard.TopCategories.Metric);
        Assert.Equal(35m, dashboard.TopCategories.Total);
        Assert.Equal(primaryCategoryId, dashboard.TopCategories.Items[0].CategoryId);
        Assert.Equal(25m, dashboard.TopCategories.Items[0].RedeemedValue);
        Assert.Equal("ActivatedCardCount", dashboard.TopPlans.Metric);
        Assert.Equal(3m, dashboard.TopPlans.Total);
        Assert.Equal(primaryPlanId, dashboard.TopPlans.Items[0].PlanId);
        Assert.Equal(2, dashboard.TopPlans.Items[0].ActivatedCardCount);
        Assert.Equal(12m, dashboard.OutstandingLiability.Single(
            item => item.Kind == CardPlanEntitlementKind.GoodsCredit).RemainingAmount);
        Assert.Equal(4m, dashboard.OutstandingLiability.Single(
            item => item.Kind == CardPlanEntitlementKind.ServiceCredit).RemainingAmount);
        Assert.Equal(3m, dashboard.OutstandingLiability.Single(
            item => item.Kind == CardPlanEntitlementKind.ServiceUnits).RemainingAmount);
        Assert.Equal(2, dashboard.TopCategories.Items.Count);
        Assert.Equal(2, dashboard.TopPlans.Items.Count);

        using JsonDocument sales = await GetJsonAsync(
            adminClient,
            $"/api/admin/reports/sales?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}");
        Assert.Equal(2, sales.RootElement.GetProperty("totalCount").GetInt32());
        Assert.Equal(3m, GetMetric(sales, "ActivatedCardCount"));
        Assert.Equal(250m, GetMetric(sales, "Revenue"));

        using JsonDocument redemptions = await GetJsonAsync(
            adminClient,
            $"/api/admin/reports/redemptions?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}");
        Assert.Equal(2, redemptions.RootElement.GetProperty("totalCount").GetInt32());
        Assert.Equal(35m, GetMetric(redemptions, "RedeemedValue"));

        using JsonDocument allRedemptions = await GetJsonAsync(
            adminClient,
            $"/api/admin/reports/redemptions?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}&includeReversed=true");
        Assert.Equal(3, allRedemptions.RootElement.GetProperty("totalCount").GetInt32());
        Assert.Equal(125m, GetMetric(allRedemptions, "RedeemedValue"));

        using JsonDocument reversedOnly = await GetJsonAsync(
            adminClient,
            $"/api/admin/reports/redemptions?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}&status=Reversed&includeReversed=true");
        Assert.Equal(1, reversedOnly.RootElement.GetProperty("totalCount").GetInt32());
        Assert.Equal(90m, GetMetric(reversedOnly, "RedeemedValue"));

        using JsonDocument balances = await GetJsonAsync(
            adminClient,
            $"/api/admin/reports/balances?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}");
        Assert.Equal(3, balances.RootElement.GetProperty("totalCount").GetInt32());
        Assert.Equal(12m, GetMetric(balances, "GoodsCredit"));
        Assert.Equal(3m, GetMetric(balances, "ServiceUnits"));

        using JsonDocument currentBalances = await GetJsonAsync(
            adminClient,
            "/api/admin/reports/balances");
        Assert.Equal(JsonValueKind.Null, currentBalances.RootElement
            .GetProperty("metadata").GetProperty("from").ValueKind);
        Assert.Equal(JsonValueKind.Null, currentBalances.RootElement
            .GetProperty("metadata").GetProperty("to").ValueKind);
        foreach (CardPlanEntitlementKind kind in Enum.GetValues<CardPlanEntitlementKind>())
        {
            decimal dashboardTotal = dashboard.OutstandingLiability
                .Where(item => item.Kind == kind)
                .Sum(item => item.RemainingAmount);
            Assert.Equal(dashboardTotal, GetMetric(currentBalances, kind.ToString()));
        }

        using JsonDocument expiring = await GetJsonAsync(adminClient, "/api/admin/reports/expiring-cards");
        Assert.Equal(1, expiring.RootElement.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            dashboard.CardsExpiringInNext30Days,
            (int)GetMetric(expiring, "ExpiringCards"));

        using JsonDocument settlements = await GetJsonAsync(
            adminClient,
            $"/api/admin/reports/settlements-summary?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}");
        Assert.Equal(0, settlements.RootElement.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task ReportCsv_HasUtf8BomEscapesFormulaTextAndAuditsTheExport()
    {
        using var factory = new ApiFactory();
        using HttpClient adminClient = await CreateClientAsync(factory, Roles.Admin);
        Guid adminId = GetUserId(adminClient);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateOnly today = MoneyGrowth.Api.Features.Settlements.CairoPeriodResolver.CairoDate(now);

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Guid userId = await CreateUserAsync(scope.ServiceProvider, Roles.User);
            var category = new Category
            {
                Name = $"CSV category {Guid.NewGuid():N}",
                NameAr = "فئة",
                SortOrder = 1
            };
            db.Categories.Add(category);
            var group = new CardPlanGroup
            {
                Type = CardPlanGroupType.Category,
                Category = category,
                Name = "CSV group",
                NameAr = "مجموعة",
                IsActive = true
            };
            db.CardPlanGroups.Add(group);
            await db.SaveChangesAsync();
            var plan = new CardPlan
            {
                CardPlanGroupId = group.Id,
                Name = "=HYPERLINK(\"https://example.test\",\"unsafe\")",
                Price = 12.5m,
                IsActive = true
            };
            db.CardPlans.Add(plan);
            await db.SaveChangesAsync();
            db.UserCards.Add(new UserCard
            {
                UserId = userId,
                CardPlanId = plan.Id,
                CardPlanGroupId = group.Id,
                CategoryId = category.Id,
                PurchasedAt = now,
                ActivatedAt = now,
                ExpiresAt = now.AddDays(30),
                Status = UserCardStatus.Active,
                PricePaid = 12.5m,
                PlanName = plan.Name,
                GroupName = group.Name,
                GroupType = group.Type
            });
            await db.SaveChangesAsync();
        }

        using HttpResponseMessage response = await adminClient.GetAsync(
            $"/api/admin/reports/sales?format=csv&from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}");
        Assert.True(
            response.StatusCode == HttpStatusCode.OK,
            await response.Content.ReadAsStringAsync());
        byte[] bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.AsSpan(0, 3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }));
        string csv = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Contains("\"'=HYPERLINK", csv);
        Assert.Contains("12.50", csv);

        using IServiceScope verifyScope = factory.Services.CreateScope();
        AppDbContext verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(await verifyDb.AdminAuditLogs.AnyAsync(log =>
            log.AdminUserId == adminId &&
            log.Action == "ReportExported" &&
            log.EntityType == "sales"));
    }

    [Fact]
    public async Task ReportCsv_StreamsAllRowsRegardlessOfRequestedPageSize()
    {
        using var factory = new ApiFactory();
        using HttpClient adminClient = await CreateClientAsync(factory, Roles.Admin);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateOnly today = MoneyGrowth.Api.Features.Settlements.CairoPeriodResolver.CairoDate(now);

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Guid userId = await CreateUserAsync(scope.ServiceProvider, Roles.User);
            var category = new Category
            {
                Name = $"Streaming category {Guid.NewGuid():N}",
                NameAr = "فئة",
                SortOrder = 1
            };
            var group = new CardPlanGroup
            {
                Type = CardPlanGroupType.Category,
                Category = category,
                Name = "Streaming group",
                NameAr = "مجموعة",
                IsActive = true
            };
            db.CardPlanGroups.Add(group);
            await db.SaveChangesAsync();

            for (int index = 1; index <= 2; index++)
            {
                var plan = new CardPlan
                {
                    CardPlanGroupId = group.Id,
                    Name = $"Streaming plan {index}",
                    Price = 10m * index,
                    IsActive = true
                };
                db.CardPlans.Add(plan);
                await db.SaveChangesAsync();
                db.UserCards.Add(new UserCard
                {
                    UserId = userId,
                    CardPlanId = plan.Id,
                    CardPlanGroupId = group.Id,
                    CategoryId = category.Id,
                    PurchasedAt = now,
                    ActivatedAt = now,
                    Status = UserCardStatus.Active,
                    PricePaid = plan.Price,
                    PlanName = plan.Name,
                    GroupName = group.Name,
                    GroupType = group.Type
                });
            }

            await db.SaveChangesAsync();
        }

        using HttpResponseMessage response = await adminClient.GetAsync(
            $"/api/admin/reports/sales?format=csv&page=1&pageSize=1&from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}",
            HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        byte[] bytes = memory.ToArray();
        Assert.True(bytes.AsSpan(0, 3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }));
        string csv = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Contains("Streaming plan 1", csv);
        Assert.Contains("Streaming plan 2", csv);
        Assert.Contains("TOTAL", csv);
    }

    [Fact]
    public async Task ReportCsv_ReturnsBadRequestWhenRowsExceedConfiguredLimit()
    {
        using var factory = new ApiFactory();
        factory.ConfigureTestSettings(csvMaxRows: 1);
        using HttpClient adminClient = await CreateClientAsync(factory, Roles.Admin);
        Guid adminId = GetUserId(adminClient);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateOnly today = MoneyGrowth.Api.Features.Settlements.CairoPeriodResolver.CairoDate(now);

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Guid userId = await CreateUserAsync(scope.ServiceProvider, Roles.User);
            var category = new Category
            {
                Name = $"Limit category {Guid.NewGuid():N}",
                NameAr = "فئة",
                SortOrder = 1
            };
            var group = new CardPlanGroup
            {
                Type = CardPlanGroupType.Category,
                Category = category,
                Name = "Limit group",
                NameAr = "مجموعة",
                IsActive = true
            };
            db.CardPlanGroups.Add(group);
            await db.SaveChangesAsync();

            for (int index = 1; index <= 2; index++)
            {
                var plan = new CardPlan
                {
                    CardPlanGroupId = group.Id,
                    Name = $"Limit plan {index}",
                    Price = 10m * index,
                    IsActive = true
                };
                db.CardPlans.Add(plan);
                await db.SaveChangesAsync();
                db.UserCards.Add(new UserCard
                {
                    UserId = userId,
                    CardPlanId = plan.Id,
                    CardPlanGroupId = group.Id,
                    CategoryId = category.Id,
                    PurchasedAt = now,
                    ActivatedAt = now,
                    Status = UserCardStatus.Active,
                    PricePaid = plan.Price,
                    PlanName = plan.Name,
                    GroupName = group.Name,
                    GroupType = group.Type
                });
            }

            await db.SaveChangesAsync();
        }

        using HttpResponseMessage response = await adminClient.GetAsync(
            $"/api/admin/reports/sales?format=csv&from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using IServiceScope verifyScope = factory.Services.CreateScope();
        AppDbContext verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await verifyDb.AdminAuditLogs.AnyAsync(log =>
            log.AdminUserId == adminId &&
            log.Action == "ReportExported" &&
            log.EntityType == "sales"));
    }

    [Fact]
    public async Task ReportCsv_IsRateLimitedPerAdmin()
    {
        using var factory = new ApiFactory();
        factory.ConfigureTestSettings(reportExportPermitLimit: 1);
        using HttpClient adminClient = await CreateClientAsync(factory, Roles.Admin);
        string path = "/api/admin/reports/sales?format=csv";

        using HttpResponseMessage accepted = await adminClient.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        using HttpResponseMessage rejected = await adminClient.GetAsync(path);
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);

        using IServiceScope verifyScope = factory.Services.CreateScope();
        AppDbContext verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await verifyDb.AdminAuditLogs.CountAsync(log =>
            log.Action == "ReportExported" &&
            log.EntityType == "sales"));
    }

    [Fact]
    public async Task ReportViews_AllowThirtyQuickJsonCallsAndRejectTheSixtyFirst()
    {
        using var factory = new ApiFactory();
        using HttpClient adminClient = await CreateClientAsync(factory, Roles.Admin);
        string[] paths =
        [
            "/api/admin/reports/sales",
            "/api/admin/reports/redemptions?format=json",
            "/api/admin/reports/balances",
            "/api/admin/reports/expiring-cards",
            "/api/admin/reports/settlements-summary",
            "/api/admin/dashboard"
        ];

        for (int call = 0; call < 30; call++)
        {
            using HttpResponseMessage response = await adminClient.GetAsync(paths[call % paths.Length]);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        for (int call = 30; call < 60; call++)
        {
            using HttpResponseMessage response = await adminClient.GetAsync("/api/admin/reports/balances");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using HttpResponseMessage rejected = await adminClient.GetAsync("/api/admin/dashboard");
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
    }

    [Fact]
    public async Task ReportCsv_EleventhExportIsRejectedWithRetryAfterForThatAdminOnly()
    {
        using var factory = new ApiFactory();
        using HttpClient adminClient = await CreateClientAsync(factory, Roles.Admin);
        using HttpClient otherAdminClient = await CreateClientAsync(factory, Roles.Admin);

        // JSON views first, to prove that they do not consume the export limit.
        for (int call = 0; call < 5; call++)
        {
            using HttpResponseMessage view = await adminClient.GetAsync("/api/admin/reports/balances");
            Assert.Equal(HttpStatusCode.OK, view.StatusCode);
        }

        for (int call = 0; call < 10; call++)
        {
            using HttpResponseMessage export = await adminClient.GetAsync(
                call % 2 == 0
                    ? "/api/admin/reports/balances?format=csv"
                    : "/api/admin/reports/sales?format=CSV");
            Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        }

        using HttpResponseMessage rejected =
            await adminClient.GetAsync("/api/admin/reports/balances?format=csv");
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.InRange(rejected.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);

        using HttpResponseMessage viewAfterRejection =
            await adminClient.GetAsync("/api/admin/reports/balances");
        Assert.Equal(HttpStatusCode.OK, viewAfterRejection.StatusCode);
        using HttpResponseMessage otherAdminExport =
            await otherAdminClient.GetAsync("/api/admin/reports/balances?format=csv");
        Assert.Equal(HttpStatusCode.OK, otherAdminExport.StatusCode);
        using HttpResponseMessage otherAdminView =
            await otherAdminClient.GetAsync("/api/admin/reports/balances");
        Assert.Equal(HttpStatusCode.OK, otherAdminView.StatusCode);
    }

    [Fact]
    public async Task DisabledUserLosesAccessAndRefreshToken_AndLastAdminCannotBeDisabled()
    {
        using var factory = new ApiFactory();
        using HttpClient adminClient = await CreateClientAsync(factory, Roles.Admin);
        Guid adminId = GetUserId(adminClient);
        HttpClient userClient;
        Guid userId;
        RefreshToken refreshToken;
        string rawRefreshToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            userId = await CreateUserAsync(scope.ServiceProvider, Roles.User);
            UserManager<AppUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            AppUser user = (await users.FindByIdAsync(userId.ToString()))!;
            ITokenService tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
            AccessToken token = tokenService.CreateAccessToken(user, [Roles.User]);
            userClient = factory.CreateClient();
            userClient.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", token.Token);

            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            refreshToken = new RefreshToken
            {
                UserId = userId,
                TokenHash = tokenService.HashToken(rawRefreshToken),
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(10)
            };
            db.RefreshTokens.Add(refreshToken);
            await db.SaveChangesAsync();
        }

        using (userClient)
        using (HttpResponseMessage disabled = await adminClient.PostAsJsonAsync(
            $"/api/admin/users/{userId}/disable",
            new DisableUserRequest("requested by customer")))
        {
            Assert.Equal(HttpStatusCode.NoContent, disabled.StatusCode);
            using HttpResponseMessage protectedResponse = await userClient.GetAsync("/api/cards/my");
            Assert.Equal(HttpStatusCode.Unauthorized, protectedResponse.StatusCode);
            using HttpResponseMessage refreshResponse = await adminClient.PostAsJsonAsync(
                "/api/auth/refresh",
                new RefreshRequest(rawRefreshToken));
            Assert.Equal(HttpStatusCode.Unauthorized, refreshResponse.StatusCode);
        }

        using (IServiceScope verifyScope = factory.Services.CreateScope())
        {
            AppDbContext db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            RefreshToken revoked = await db.RefreshTokens.SingleAsync(token => token.Id == refreshToken.Id);
            Assert.NotNull(revoked.RevokedAt);
            Assert.True(await db.AdminAuditLogs.AnyAsync(log =>
                log.AdminUserId == adminId &&
                log.Action == "UserDisabled" &&
                log.EntityId == userId));
        }

        using HttpResponseMessage selfDisable = await adminClient.PostAsJsonAsync(
            $"/api/admin/users/{adminId}/disable",
            new DisableUserRequest("self-disable attempt"));
        Assert.Equal(HttpStatusCode.Conflict, selfDisable.StatusCode);

        Guid targetAdminId;
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            targetAdminId = await CreateUserAsync(scope.ServiceProvider, Roles.Admin);
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            AppUser actor = await db.Users.SingleAsync(user => user.Id == adminId);
            actor.IsActive = false;
            await db.SaveChangesAsync();

            IAdminUserService service = scope.ServiceProvider.GetRequiredService<IAdminUserService>();
            await Assert.ThrowsAsync<MoneyGrowth.Api.Common.Errors.ConflictException>(() =>
                service.DisableAsync(
                    Guid.NewGuid(),
                    targetAdminId,
                    new DisableUserRequest("last administrator"),
                    CancellationToken.None));
            await Assert.ThrowsAsync<MoneyGrowth.Api.Common.Errors.ConflictException>(() =>
                service.SetRolesAsync(
                    Guid.NewGuid(),
                    targetAdminId,
                    new SetUserRolesRequest([Roles.User]),
                    CancellationToken.None));
        }
    }

    [Fact]
    public async Task AdminActionAndAuditLogRollbackTogether()
    {
        using var factory = new ApiFactory();
        using IServiceScope scope = factory.Services.CreateScope();
        Guid adminId = await CreateUserAsync(scope.ServiceProvider, Roles.Admin);
        Guid targetId = await CreateUserAsync(scope.ServiceProvider, Roles.User);
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var refreshToken = new RefreshToken
        {
            UserId = targetId,
            TokenHash = Guid.NewGuid().ToString("N"),
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(1)
        };
        db.RefreshTokens.Add(refreshToken);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TRIGGER FailAuditInsert
            BEFORE INSERT ON AdminAuditLogs
            BEGIN
                SELECT RAISE(ABORT, 'audit insert rejected');
            END;
            """);

        IAdminUserService service = scope.ServiceProvider.GetRequiredService<IAdminUserService>();
        await Assert.ThrowsAsync<DbUpdateException>(() => service.DisableAsync(
            adminId,
            targetId,
            new DisableUserRequest("transaction rollback"),
            CancellationToken.None));

        db.ChangeTracker.Clear();
        Assert.True(await db.Users.Where(user => user.Id == targetId)
            .Select(user => user.IsActive)
            .SingleAsync());
        Assert.Null(await db.RefreshTokens.Where(token => token.Id == refreshToken.Id)
            .Select(token => token.RevokedAt)
            .SingleAsync());
        Assert.False(await db.AdminAuditLogs.AnyAsync(log => log.EntityId == targetId));
    }

    [Fact]
    public async Task DashboardSections_AreSeededOnceAndAdminEditsArePreserved()
    {
        using var factory = new ApiFactory();
        using HttpClient adminClient = await CreateClientAsync(factory, Roles.Admin);
        Guid adminId = GetUserId(adminClient);

        using HttpResponseMessage initial = await adminClient.GetAsync("/api/admin/dashboard/sections");
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        DashboardSectionResponse[] sections =
            (await initial.Content.ReadFromJsonAsync<DashboardSectionResponse[]>(JsonOptions))!;
        Assert.Equal(12, sections.Length);

        DashboardSectionResponse section = sections.Single(item => item.Key == "overview");
        using HttpResponseMessage updated = await adminClient.PutAsJsonAsync(
            $"/api/admin/dashboard/sections/{section.Id}",
            new DashboardSectionUpdateRequest("Operations", "العمليات", false, 5));
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            await DbSeeder.SeedAsync(scope.ServiceProvider);
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            DashboardSection saved = await db.DashboardSections.SingleAsync(item => item.Id == section.Id);
            Assert.Equal("Operations", saved.Title);
            Assert.False(saved.IsEnabled);
            Assert.True(await db.AdminAuditLogs.AnyAsync(log =>
                log.AdminUserId == adminId &&
                log.Action == "DashboardSectionUpdated" &&
                log.EntityId == section.Id));
        }
    }

    [Fact]
    public async Task NonAdmin_IsForbiddenFromEveryNewAdminRouteGroup()
    {
        using var factory = new ApiFactory();
        using HttpClient userClient = await CreateClientAsync(factory, Roles.User);

        string[] paths =
        [
            "/api/admin/dashboard",
            "/api/admin/dashboard/sections",
            "/api/admin/reports/sales",
            "/api/admin/users",
            "/api/admin/audit-logs"
        ];

        foreach (string path in paths)
        {
            using HttpResponseMessage response = await userClient.GetAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    private static UserCard NewCard(
        Guid userId,
        CardPlan plan,
        CardPlanGroup group,
        Category category,
        DateTimeOffset now,
        UserCardStatus status,
        decimal price,
        DateTimeOffset expiry)
        => new()
        {
            UserId = userId,
            CardPlanId = plan.Id,
            CardPlanGroupId = group.Id,
            CategoryId = category.Id,
            PurchasedAt = now,
            ActivatedAt = now,
            ExpiresAt = expiry,
            Status = status,
            PricePaid = price,
            PlanName = plan.Name,
            GroupName = group.Name,
            GroupType = group.Type
        };

    private static UserCardBalance NewBalance(
        UserCard card,
        CardPlanEntitlementKind kind,
        decimal amount)
        => new()
        {
            UserCardId = card.Id,
            Kind = kind,
            InitialAmount = amount,
            RemainingAmount = amount,
            RowVersion = [1]
        };

    private static async Task<HttpClient> CreateClientAsync(ApiFactory factory, string role)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        Guid userId = await CreateUserAsync(scope.ServiceProvider, role);
        UserManager<AppUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        AppUser user = (await users.FindByIdAsync(userId.ToString()))!;
        ITokenService tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();
        AccessToken token = tokens.CreateAccessToken(user, [role]);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token.Token);
        client.DefaultRequestHeaders.Add("X-Test-User-Id", userId.ToString("D"));
        return client;
    }

    private static async Task<Guid> CreateUserAsync(IServiceProvider services, string role)
    {
        UserManager<AppUser> users = services.GetRequiredService<UserManager<AppUser>>();
        string email = $"phase7-{role.ToLowerInvariant()}-{Guid.NewGuid():N}@example.com";
        var user = new AppUser
        {
            Email = email,
            UserName = email,
            EmailConfirmed = true,
            DisplayName = "Phase 7 user"
        };
        Assert.True((await users.CreateAsync(user, "UserPass1")).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        return user.Id;
    }

    private static Guid GetUserId(HttpClient client)
        => Guid.Parse(client.DefaultRequestHeaders.GetValues("X-Test-User-Id").Single());

    private static async Task<JsonDocument> GetJsonAsync(HttpClient client, string path)
    {
        using HttpResponseMessage response = await client.GetAsync(path);
        Assert.True(
            response.StatusCode == HttpStatusCode.OK,
            await response.Content.ReadAsStringAsync());
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static decimal GetMetric(JsonDocument report, string name)
        => report.RootElement
            .GetProperty("totals")
            .EnumerateArray()
            .Single(total => total.GetProperty("metric").GetString() == name)
            .GetProperty("value")
            .GetDecimal();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
