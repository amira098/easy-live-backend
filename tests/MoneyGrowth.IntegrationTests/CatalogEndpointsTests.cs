using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.Catalog;

namespace MoneyGrowth.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class CatalogEndpointsTests(ApiFactory factory)
{
    [Fact]
    public async Task AdminCatalogFlow_CreatesCategoryProviderBranchAndStaff()
    {
        using IServiceScope setupScope = factory.Services.CreateScope();
        var userManager = setupScope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var tokenService = setupScope.ServiceProvider.GetRequiredService<ITokenService>();

        string adminEmail = $"admin-{Guid.NewGuid():N}@example.com";
        var admin = new AppUser
        {
            UserName = adminEmail,
            Email = adminEmail,
            EmailConfirmed = true,
            DisplayName = "Catalog Admin"
        };
        IdentityResult created = await userManager.CreateAsync(admin, "AdminPass1");
        Assert.True(created.Succeeded);
        Assert.True((await userManager.AddToRoleAsync(admin, Roles.Admin)).Succeeded);

        IList<string> roles = await userManager.GetRolesAsync(admin);
        MoneyGrowth.Api.Auth.AccessToken accessToken =
            tokenService.CreateAccessToken(admin, roles);

        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken.Token);

        HttpResponseMessage categoryResponse = await client.PostAsJsonAsync(
            "/api/admin/categories",
            new CategoryUpsertRequest("Retail", "تجزئة", null, 1, true));
        Assert.Equal(HttpStatusCode.Created, categoryResponse.StatusCode);
        CategoryResponse category =
            (await categoryResponse.Content.ReadFromJsonAsync<CategoryResponse>())!;

        HttpResponseMessage providerResponse = await client.PostAsJsonAsync(
            "/api/admin/providers",
            new CreateProviderRequest(
                category.Id,
                "Test Provider",
                null,
                $"provider-{Guid.NewGuid():N}@example.com",
                12.5m,
                true));
        Assert.Equal(HttpStatusCode.Created, providerResponse.StatusCode);
        ProviderResponse provider =
            (await providerResponse.Content.ReadFromJsonAsync<ProviderResponse>())!;
        Assert.False(string.IsNullOrWhiteSpace(provider.OwnerTemporaryPassword));

        HttpResponseMessage branchResponse = await client.PostAsJsonAsync(
            $"/api/admin/providers/{provider.Id}/branches",
            new CreateBranchRequest("Main Branch", "Cairo", 30.0444m, 31.2357m, true));
        Assert.Equal(HttpStatusCode.Created, branchResponse.StatusCode);
        BranchResponse branch =
            (await branchResponse.Content.ReadFromJsonAsync<BranchResponse>())!;

        HttpResponseMessage staffResponse = await client.PostAsJsonAsync(
            "/api/admin/staff",
            new AssignStaffRequest(provider.OwnerUserId, branch.Id, StaffRole.Cashier));
        Assert.Equal(HttpStatusCode.Created, staffResponse.StatusCode);

        HttpResponseMessage publicCategories = await client.GetAsync("/api/categories");
        Assert.Equal(HttpStatusCode.OK, publicCategories.StatusCode);
        IReadOnlyList<CategoryResponse>? categories =
            await publicCategories.Content.ReadFromJsonAsync<IReadOnlyList<CategoryResponse>>();
        Assert.Contains(categories!, item => item.Id == category.Id);

        HttpResponseMessage publicProviders = await client.GetAsync(
            $"/api/categories/{category.Id}/providers?page=1&pageSize=20");
        Assert.Equal(HttpStatusCode.OK, publicProviders.StatusCode);
        var providers = await publicProviders.Content.ReadFromJsonAsync<
            PagedProvidersResponse>();
        Assert.NotNull(providers);
        Assert.Contains(providers.Items, item => item.Id == provider.Id);
        Assert.Contains(providers.Items.Single(item => item.Id == provider.Id).Branches,
            item => item.Id == branch.Id);
    }

    [Fact]
    public async Task SoftDisable_ClearsCategoryFromPublicCatalog()
    {
        using IServiceScope setupScope = factory.Services.CreateScope();
        var userManager = setupScope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var tokenService = setupScope.ServiceProvider.GetRequiredService<ITokenService>();
        string email = $"admin-{Guid.NewGuid():N}@example.com";
        var admin = new AppUser { Email = email, UserName = email, EmailConfirmed = true };
        Assert.True((await userManager.CreateAsync(admin, "AdminPass1")).Succeeded);
        Assert.True((await userManager.AddToRoleAsync(admin, Roles.Admin)).Succeeded);

        AccessToken token = tokenService.CreateAccessToken(admin, [Roles.Admin]);
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token.Token);

        HttpResponseMessage created = await client.PostAsJsonAsync(
            "/api/admin/categories",
            new CategoryUpsertRequest("Disabled", "معطل", null, 99, true));
        CategoryResponse category = (await created.Content.ReadFromJsonAsync<CategoryResponse>())!;

        HttpResponseMessage deleted = await client.DeleteAsync(
            $"/api/admin/categories/{category.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        IReadOnlyList<CategoryResponse>? categories =
            await (await client.GetAsync("/api/categories"))
                .Content.ReadFromJsonAsync<IReadOnlyList<CategoryResponse>>();
        Assert.DoesNotContain(categories!, item => item.Id == category.Id);
    }

    private sealed record PagedProvidersResponse(
        IReadOnlyList<CatalogProviderResponse> Items,
        int Page,
        int PageSize,
        int TotalCount);
}
