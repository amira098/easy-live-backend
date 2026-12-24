using Microsoft.EntityFrameworkCore;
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
}
