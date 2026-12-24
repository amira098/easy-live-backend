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
using MoneyGrowth.Api.Features.CardPlans;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class CardPlanEndpointsTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    [Fact]
    public async Task CreatePlanWithoutEntitlements_IsRejected()
    {
        using HttpClient client = await CreateAdminClientAsync();

        CardPlanGroupResponse group = await CreateGroupAsync(client);

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/admin/card-plans",
            new CreateCardPlanRequest(
                group.Id,
                "Empty Plan",
                100m,
                30,
                true,
                0,
                []));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task EditingPlan_DoesNotDuplicateOrAlterEntitlementRows()
    {
        using HttpClient client = await CreateAdminClientAsync();

        CardPlanGroupResponse group = await CreateGroupAsync(client);
        CardPlanResponse plan = await CreatePlanAsync(client, group);

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Guid entitlementId = plan.Entitlements.Single().Id;
        CardPlanEntitlement original = await db.CardPlanEntitlements
            .AsNoTracking()
            .SingleAsync(entitlement => entitlement.Id == entitlementId);

        HttpResponseMessage edited = await client.PutAsJsonAsync(
            $"/api/admin/card-plans/{plan.Id}",
            new UpdateCardPlanRequest("Edited Plan", 150m, 60, true, 2));
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);

        CardPlanEntitlement unchanged = await db.CardPlanEntitlements
            .AsNoTracking()
            .SingleAsync(entitlement => entitlement.Id == entitlementId);

        Assert.Equal(original.Kind, unchanged.Kind);
        Assert.Equal(original.Amount, unchanged.Amount);
        Assert.Equal(original.CategoryId, unchanged.CategoryId);
        Assert.Equal(original.ServiceCode, unchanged.ServiceCode);

        int entitlementCount = await db.CardPlanEntitlements.CountAsync(
            entitlement => entitlement.CardPlanId == plan.Id);
        Assert.Equal(1, entitlementCount);
    }

    [Fact]
    public async Task DeactivatedPlan_IsHiddenFromUsers()
    {
        using HttpClient adminClient = await CreateAdminClientAsync();
        CardPlanGroupResponse group = await CreateGroupAsync(adminClient);
        CardPlanResponse plan = await CreatePlanAsync(adminClient, group);

        HttpResponseMessage deactivate = await adminClient.PatchAsync(
            $"/api/admin/card-plans/{plan.Id}/deactivate",
            null);
        Assert.Equal(HttpStatusCode.NoContent, deactivate.StatusCode);

        using HttpClient userClient = await CreateUserClientAsync();
        HttpResponseMessage response = await userClient.GetAsync(
            $"/api/card-plan-groups/{group.Id}/plans");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        IReadOnlyList<CardPlanResponse>? plans =
            await response.Content.ReadFromJsonAsync<IReadOnlyList<CardPlanResponse>>(JsonOptions);
        Assert.DoesNotContain(plans!, item => item.Id == plan.Id);
    }

    [Fact]
    public async Task Duplicate_PreservesEntitlementsAndCreatesInactivePlan()
    {
        using HttpClient client = await CreateAdminClientAsync();
        CardPlanGroupResponse group = await CreateGroupAsync(client);
        CardPlanResponse plan = await CreatePlanAsync(client, group);

        HttpResponseMessage duplicated = await client.PostAsync(
            $"/api/admin/card-plans/{plan.Id}/duplicate",
            null);
        Assert.Equal(HttpStatusCode.Created, duplicated.StatusCode);

        CardPlanResponse copy =
            (await duplicated.Content.ReadFromJsonAsync<CardPlanResponse>(JsonOptions))!;
        Assert.False(copy.IsActive);
        Assert.NotEqual(plan.Id, copy.Id);
        Assert.Equal(plan.Entitlements.Count, copy.Entitlements.Count);
        Assert.Equal(plan.Entitlements[0].Amount, copy.Entitlements[0].Amount);
    }

    private async Task<HttpClient> CreateAdminClientAsync()
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AppUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        ITokenService tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();

        string email = $"admin-{Guid.NewGuid():N}@example.com";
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

    private async Task<HttpClient> CreateUserClientAsync()
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AppUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        ITokenService tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();

        string email = $"user-{Guid.NewGuid():N}@example.com";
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

    private async Task<CardPlanGroupResponse> CreateGroupAsync(HttpClient client)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/admin/card-plan-groups",
            new CardPlanGroupUpsertRequest(
                CardPlanGroupType.Group,
                null,
                $"Group-{Guid.NewGuid():N}",
                "مجموعة",
                null,
                null,
                true,
                1));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CardPlanGroupResponse>(JsonOptions))!;
    }

    private async Task<CardPlanResponse> CreatePlanAsync(
        HttpClient client,
        CardPlanGroupResponse group)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/admin/card-plans",
            new CreateCardPlanRequest(
                group.Id,
                $"Plan-{Guid.NewGuid():N}",
                100m,
                30,
                true,
                1,
                [
                    new CardPlanEntitlementRequest(
                        CardPlanEntitlementKind.GoodsCredit,
                        500m,
                        null,
                        null)
                ]));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CardPlanResponse>(JsonOptions))!;
    }
}
