using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

public sealed class AccountSecurityMigrationTests
{
    [Fact]
    public async Task Phase8A2Migration_AppliesOnSqliteAndDefaultsMustChangePasswordToFalse()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .ConfigureWarnings(warnings =>
                warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;

        await using var db = new AppDbContext(options);
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TABLE AspNetUsers (Id TEXT NOT NULL PRIMARY KEY);");
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TABLE __EFMigrationsHistory " +
            "(MigrationId TEXT NOT NULL PRIMARY KEY, ProductVersion TEXT NOT NULL);");
        // Only earlier migrations: a later one marked as applied would be rolled back by targeting this one.
        foreach (string migration in db.Database.GetMigrations()
            .TakeWhile(migration => migration != "20261224145014_Phase8A2AccountSecurity"))
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ({migration}, '10.0.0');");
        }
        await db.GetService<IMigrator>()
            .MigrateAsync("20261224145014_Phase8A2AccountSecurity");

        string? mustChangePasswordDefault = null;
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA table_info('AspNetUsers')";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            if (string.Equals(reader.GetString(1), "MustChangePassword", StringComparison.Ordinal))
            {
                mustChangePasswordDefault = reader.GetString(4);
            }
        }

        Assert.Equal("0", mustChangePasswordDefault);
        Assert.Contains(
            "20261224145014_Phase8A2AccountSecurity",
            await db.Database.GetAppliedMigrationsAsync());
    }
}
