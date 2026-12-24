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
using MoneyGrowth.Api.Features.Catalog;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class CatalogItemEndpointsTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    [Fact]
    public async Task Provider_CannotEditAnotherProvidersItem()
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        UserManager<AppUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        ITokenService tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();

        Category category = await CreateCategoryAsync(db);
        Provider ownerProvider = await CreateProviderAsync(db, users, tokens, category, "Provider A");
        Provider foreignProvider = await CreateProviderAsync(db, users, tokens, category, "Provider B");

        CatalogItem foreignItem = new()
        {
            ProviderId = foreignProvider.Id,
            Type = CatalogItemType.Goods,
            Name = "Foreign Item",
            Price = 100m,
            IsActive = true
        };
        db.CatalogItems.Add(foreignItem);
        await db.SaveChangesAsync();

        AppUser owner = await users.FindByIdAsync(ownerProvider.OwnerUserId.ToString()) ??
            throw new InvalidOperationException("Provider owner missing.");
        AccessToken ownerToken = tokens.CreateAccessToken(owner, [Roles.Provider]);

        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", ownerToken.Token);

        HttpResponseMessage response = await client.PutAsJsonAsync(
            $"/api/provider/items/{foreignItem.Id}",
            new CatalogItemUpsertRequest(
                CatalogItemType.Goods,
                "Changed",
                null,
                null,
                50m,
                "piece",
                null,
                true));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Provider_CrudBulkUpdateAndPublicFiltering_Work()
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        UserManager<AppUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        ITokenService tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();

        Category category = await CreateCategoryAsync(db);
        Provider provider = await CreateProviderAsync(db, users, tokens, category, "Catalog Provider");
        AppUser owner = await users.FindByIdAsync(provider.OwnerUserId.ToString()) ??
            throw new InvalidOperationException("Provider owner missing.");
        AccessToken ownerToken = tokens.CreateAccessToken(owner, [Roles.Provider]);

        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", ownerToken.Token);

        HttpResponseMessage created = await client.PostAsJsonAsync(
            "/api/provider/items",
            new CatalogItemUpsertRequest(
                CatalogItemType.Service,
                "Car Wash",
                "Exterior wash",
                null,
                20m,
                "service",
                "WASH",
                true));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        CatalogItemResponse item = (await created.Content.ReadFromJsonAsync<CatalogItemResponse>(JsonOptions))!;

        HttpResponseMessage bulk = await client.PostAsJsonAsync(
            "/api/provider/items/bulk-prices",
            new BulkCatalogPriceUpdateRequest(
                BulkPriceMode.FixedList,
                [new CatalogItemPriceUpdate(item.Id, 25m)]));
        Assert.Equal(HttpStatusCode.OK, bulk.StatusCode);

        HttpResponseMessage publicList = await client.GetAsync(
            $"/api/providers/{provider.Id}/items?type=Service&search=wash&page=1&pageSize=20");
        Assert.Equal(HttpStatusCode.OK, publicList.StatusCode);
        var response = await publicList.Content.ReadFromJsonAsync<
            PagedResultResponse<CatalogItemResponse>>(JsonOptions);
        Assert.NotNull(response);
        Assert.Contains(response.Items, catalogItem =>
            catalogItem.Id == item.Id &&
            catalogItem.Price == 25m &&
            catalogItem.ServiceCode == "WASH");

        HttpResponseMessage deactivate = await client.PatchAsync(
            $"/api/provider/items/{item.Id}/deactivate",
            null);
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
    }

    private static async Task<Category> CreateCategoryAsync(AppDbContext db)
    {
        var category = new Category
        {
            Name = $"Category-{Guid.NewGuid():N}",
            NameAr = "فئة",
            SortOrder = 1,
            IsActive = true
        };
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        return category;
    }

    private static async Task<Provider> CreateProviderAsync(
        AppDbContext db,
        UserManager<AppUser> users,
        ITokenService tokens,
        Category category,
        string name)
    {
        string email = $"{Guid.NewGuid():N}@example.com";
        var owner = new AppUser
        {
            Email = email,
            UserName = email,
            EmailConfirmed = true
        };
        IdentityResult created = await users.CreateAsync(owner, "ProviderPass1");
        if (!created.Succeeded)
        {
            throw new InvalidOperationException(string.Join(",", created.Errors.Select(error => error.Description)));
        }

        Assert.True((await users.AddToRoleAsync(owner, Roles.Provider)).Succeeded);

        var provider = new Provider
        {
            CategoryId = category.Id,
            Name = $"{name}-{Guid.NewGuid():N}",
            OwnerUserId = owner.Id,
            CommissionPercent = 10m,
            IsActive = true
        };
        db.Providers.Add(provider);
        await db.SaveChangesAsync();
        return provider;
    }

    private sealed record PagedResultResponse<T>(
        IReadOnlyList<T> Items,
        int Page,
        int PageSize,
        int TotalCount);
}
