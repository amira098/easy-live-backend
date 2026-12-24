using System.Net;
using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MoneyGrowth.Api.Common.DatabaseCommands;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

public sealed class DatabaseCommandIntegrationTests
{
    [Fact]
    public async Task HostStarts_WhenWebApplicationFactoryPassesArbitraryArguments()
    {
        using var factory = new ApiFactory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public void TestingEnvironment_SkipsDatabaseCommandMode()
    {
        using var factory = new ApiFactory();

        IHostEnvironment environment = factory.Services.GetRequiredService<IHostEnvironment>();

        Assert.Equal("Testing", environment.EnvironmentName);
        Assert.False(Program.IsDatabaseCommandModeEnabled(environment));
    }

    [Fact]
    public async Task ExecuteAsync_MigrateRunsMigrationsOnSQLite()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var services = new ServiceCollection();
        services.AddAppDbContext(options => options
            .UseSqlite(connection)
            .ReplaceService<IMigrationsAssembly, TestMigrationsAssembly>()
            .ConfigureWarnings(warnings =>
                warnings.Ignore(RelationalEventId.PendingModelChangesWarning)));
        await using ServiceProvider serviceProvider = services.BuildServiceProvider();
        await using AsyncServiceScope scope = serviceProvider.CreateAsyncScope();

        await DatabaseCommandExecutor.ExecuteAsync(
            new DatabaseCommand(DatabaseCommandKind.Migrate, null),
            scope.ServiceProvider);

        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Contains(
            "20260101000000_TestMigration",
            await db.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task ExecuteAsync_GenerateScriptWithoutPath_ThrowsClearError()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        var services = new ServiceCollection();
        services.AddAppDbContext(options => options.UseSqlite(connection));
        await using ServiceProvider serviceProvider = services.BuildServiceProvider();
        await using AsyncServiceScope scope = serviceProvider.CreateAsyncScope();

        ArgumentException exception = await Assert.ThrowsAsync<ArgumentException>(
            () => DatabaseCommandExecutor.ExecuteAsync(
                new DatabaseCommand(DatabaseCommandKind.GenerateIdempotentScript, null),
                scope.ServiceProvider));

        Assert.Contains("requires an output path", exception.Message, StringComparison.Ordinal);
    }

    private sealed class TestMigrationsAssembly : IMigrationsAssembly
    {
        private const string MigrationId = "20260101000000_TestMigration";

        public IReadOnlyDictionary<string, TypeInfo> Migrations { get; } =
            new Dictionary<string, TypeInfo>
            {
                [MigrationId] = typeof(TestMigration).GetTypeInfo()
            };

        public Microsoft.EntityFrameworkCore.Infrastructure.ModelSnapshot? ModelSnapshot => null;
        public Assembly Assembly => typeof(TestMigrationsAssembly).Assembly;

        public string? FindMigrationId(string nameOrId)
            => string.Equals(nameOrId, MigrationId, StringComparison.Ordinal)
                ? MigrationId
                : null;

        public Migration CreateMigration(TypeInfo migrationClass, string activeProvider)
        {
            var migration = (Migration)Activator.CreateInstance(migrationClass.AsType())!;
            migration.ActiveProvider = activeProvider;
            return migration;
        }
    }

    [Migration("20260101000000_TestMigration")]
    public sealed class TestMigration : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TestMigrationTable",
                columns: table => new
                {
                    Id = table.Column<int>(nullable: false)
                        .Annotation("Sqlite:Autoincrement", true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TestMigrationTable", x => x.Id);
                });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable("TestMigrationTable");
        }
    }
}
