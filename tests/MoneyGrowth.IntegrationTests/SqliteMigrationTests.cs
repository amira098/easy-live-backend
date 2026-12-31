using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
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
        Assert.Contains("RedemptionTokenId", await GetColumnNamesAsync(db, "Redemptions"));
        Assert.Contains("DisabledByProviderId", await GetColumnNamesAsync(db, "AspNetUsers"));
        Assert.DoesNotContain("CommissionAmount", await GetColumnNamesAsync(db, "Settlements"));
        Assert.DoesNotContain("NetAmount", await GetColumnNamesAsync(db, "Settlements"));
        Assert.Contains("Amount", await GetColumnNamesAsync(db, "SettlementLines"));
        Assert.DoesNotContain("CommissionAmount", await GetColumnNamesAsync(db, "SettlementLines"));
        Assert.DoesNotContain("NetAmount", await GetColumnNamesAsync(db, "SettlementLines"));
    }

    [Fact]
    public async Task RedemptionTokenLinkMigration_KeepsExistingRedemptionsAndLines()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .ConfigureWarnings(warnings =>
                warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        await using var db = new AppDbContext(options);
        await db.GetService<IMigrator>().MigrateAsync("20261230141841_Phase8CStaffAccounts");

        // Only the rows under test matter, so their user, branch, provider and item are not created.
        await db.Database.ExecuteSqlRawAsync(
            """
            PRAGMA foreign_keys = OFF;
            INSERT INTO Redemptions
                (Id, UserId, BranchId, ProviderId, CashierUserId, TotalAmount, Status, IdempotencyKey, RowVersion, CreatedAt)
            VALUES
                ('R1', 'U', 'B', 'P', 'C', 10, 'Completed', 'key-1', X'01', '2026-12-30'),
                ('R2', 'U', 'B', 'P', 'C', 10, 'Reversed', 'key-2', X'01', '2026-12-30');
            INSERT INTO RedemptionLines
                (Id, RedemptionId, CatalogItemId, Type, ItemNameSnapshot, Quantity, UnitPriceSnapshot, LineTotal, CreatedAt)
            VALUES
                ('L1', 'R1', 'I', 'Goods', 'Item', 1, 10, 10, '2026-12-30');
            PRAGMA foreign_keys = ON;
            """);

        await db.Database.MigrateAsync();

        Assert.Equal(2, await CountAsync(db, "SELECT COUNT(*) AS Value FROM Redemptions WHERE RedemptionTokenId IS NULL"));
        Assert.Equal(1, await CountAsync(db, "SELECT COUNT(*) AS Value FROM RedemptionLines WHERE RedemptionId = 'R1'"));
        Assert.Equal(1, await CountAsync(
            db,
            "SELECT COUNT(*) AS Value FROM pragma_index_list('Redemptions') " +
            "WHERE name = 'IX_Redemptions_RedemptionTokenId' AND \"unique\" = 1 AND partial = 1"));
        Assert.Equal(1, await CountAsync(
            db,
            "SELECT COUNT(*) AS Value FROM pragma_foreign_key_list('Redemptions') " +
            "WHERE \"table\" = 'RedemptionTokens' AND on_delete = 'RESTRICT'"));

        await db.GetService<IMigrator>().MigrateAsync("20261230141841_Phase8CStaffAccounts");

        Assert.DoesNotContain("RedemptionTokenId", await GetColumnNamesAsync(db, "Redemptions"));
        Assert.Equal(2, await CountAsync(db, "SELECT COUNT(*) AS Value FROM Redemptions"));
        Assert.Equal(1, await CountAsync(db, "SELECT COUNT(*) AS Value FROM RedemptionLines"));
    }

    private static Task<int> CountAsync(AppDbContext db, string sql)
        => db.Database.SqlQueryRaw<int>(sql).SingleAsync();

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
