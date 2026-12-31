using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

public sealed class SqlServerMigrationTests
{
    [SqlServerFact]
    public async Task Phase8A2MigrationAndChangePasswordWorkOnSqlServer()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        await using var factory = new SqlServerApiFactory(database.ConnectionString);
        string email = $"sql-security-{Guid.NewGuid():N}@example.com";

        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AppUser> users =
            scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            MustChangePassword = true
        };
        IdentityResult created = await users.CreateAsync(user, "Passw0rdOK");
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
        IdentityResult role = await users.AddToRoleAsync(user, Roles.User);
        Assert.True(role.Succeeded, string.Join("; ", role.Errors.Select(e => e.Description)));

        using HttpClient client = factory.CreateClient();
        HttpResponseMessage login = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(email, "Passw0rdOK"));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        AuthResponse original =
            await login.Content.ReadFromJsonAsync<AuthResponse>()
            ?? throw new InvalidOperationException();

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/auth/change-password");
        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", original.AccessToken);
        request.Content = JsonContent.Create(
            new ChangePasswordRequest("Passw0rdOK", "ChangedP4ss"));
        HttpResponseMessage changed = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        AuthResponse fresh =
            await changed.Content.ReadFromJsonAsync<AuthResponse>()
            ?? throw new InvalidOperationException();
        Assert.NotEqual(original.RefreshToken, fresh.RefreshToken);
    }

    [SqlServerFact]
    public async Task PhaseMigrationsApplyOnSqlServerAndCreateExpiryUniquenessIndex()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(
                database.ConnectionString,
                sqlServer => sqlServer.EnableRetryOnFailure())
            .Options;
        await using var db = new AppDbContext(options);
        await db.Database.MigrateAsync();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        long uniqueIndexes = await db.Database.SqlQueryRaw<long>(
                "SELECT COUNT_BIG(*) AS [Value] FROM sys.indexes " +
                "WHERE object_id = OBJECT_ID(N'[dbo].[CardExpiryNotifications]') " +
                "AND name = N'IX_CardExpiryNotifications_CardId_ThresholdDays' AND is_unique = 1")
            .SingleAsync();
        Assert.Equal(1, uniqueIndexes);
        long tokenLinkIndexes = await db.Database.SqlQueryRaw<long>(
                "SELECT COUNT_BIG(*) AS [Value] FROM sys.indexes " +
                "WHERE object_id = OBJECT_ID(N'[dbo].[Redemptions]') " +
                "AND name = N'IX_Redemptions_RedemptionTokenId' AND is_unique = 1 AND has_filter = 1")
            .SingleAsync();
        Assert.Equal(1, tokenLinkIndexes);
    }

    [SqlServerFact]
    public async Task FixCardBalanceConcurrencyToken_PreservesExistingBalancesWithToken()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(
                database.ConnectionString,
                sqlServer => sqlServer.EnableRetryOnFailure())
            .Options;
        await using var db = new AppDbContext(options);
        IMigrator migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261221145527_Phase4CardPurchaseWalletLedger");

        Guid userId = Guid.CreateVersion7();
        Guid userCardId = Guid.CreateVersion7();
        Guid balanceId = Guid.CreateVersion7();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [AspNetUsers]
                ([Id], [EmailConfirmed], [PhoneNumberConfirmed], [TwoFactorEnabled], [LockoutEnabled], [AccessFailedCount])
            VALUES
                ({userId}, 0, 0, 0, 0, 0)
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [UserCards]
                ([Id], [UserId], [CardPlanId], [CardPlanGroupId], [PurchasedAt], [Status], [PricePaid],
                 [PlanName], [GroupName], [GroupType], [CreatedAt])
            VALUES
                ({userCardId}, {userId}, {Guid.CreateVersion7()}, {Guid.CreateVersion7()}, {now},
                 N'Active', 10, N'Migration test', N'Migration test', N'Group', {now})
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [UserCardBalances]
                ([Id], [UserCardId], [Kind], [InitialAmount], [RemainingAmount], [CreatedAt])
            VALUES
                ({balanceId}, {userCardId}, N'GoodsCredit', 10, 10, {now})
            """);

        await db.Database.MigrateAsync();

        long survivingBalances = await db.Database.SqlQuery<long>(
                $"""
                SELECT COUNT_BIG(*) AS [Value]
                FROM [UserCardBalances]
                WHERE [Id] = {balanceId}
                    AND [RowVersion] IS NOT NULL
                    AND DATALENGTH([RowVersion]) > 0
                """)
            .SingleAsync();
        Assert.Equal(1L, survivingBalances);
    }
}
