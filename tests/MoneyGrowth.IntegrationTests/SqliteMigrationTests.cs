using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

public sealed class SqliteMigrationTests
{
    [Fact]
    public async Task AllMigrationsApplyToAnEmptySqliteDatabaseWithoutCommissionColumns()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .ConfigureWarnings(warnings =>
                warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        await using var db = new AppDbContext(options);

        await db.Database.MigrateAsync();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.DoesNotContain("CommissionPercent", await GetColumnNamesAsync(db, "Providers"));
        Assert.DoesNotContain("CommissionPercentSnapshot", await GetColumnNamesAsync(db, "Redemptions"));
        Assert.Contains("TotalAmount", await GetColumnNamesAsync(db, "Settlements"));
        Assert.Contains("DisabledByProviderId", await GetColumnNamesAsync(db, "AspNetUsers"));
        Assert.DoesNotContain("CommissionAmount", await GetColumnNamesAsync(db, "Settlements"));
        Assert.DoesNotContain("NetAmount", await GetColumnNamesAsync(db, "Settlements"));
        Assert.Contains("Amount", await GetColumnNamesAsync(db, "SettlementLines"));
        Assert.DoesNotContain("CommissionAmount", await GetColumnNamesAsync(db, "SettlementLines"));
        Assert.DoesNotContain("NetAmount", await GetColumnNamesAsync(db, "SettlementLines"));
    }

    private static async Task<List<string>> GetColumnNamesAsync(
        AppDbContext db,
        string tableName)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = $"PRAGMA table_info('{tableName}')";
        await using System.Data.Common.DbDataReader reader =
            await command.ExecuteReaderAsync();
        var columns = new List<string>();
        while (await reader.ReadAsync())
        {
            columns.Add(reader.GetString(1));
        }

        return columns;
    }
}
