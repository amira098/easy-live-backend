using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

public sealed class SqlServerMigrationTests
{
    [SqlServerFact]
    public async Task PhaseMigrationsApplyOnSqlServerAndCreateExpiryUniquenessIndex()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(database.ConnectionString)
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
    }

    [SqlServerFact]
    public async Task FixCardBalanceConcurrencyToken_PreservesExistingBalancesWithToken()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(database.ConnectionString)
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
