using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MoneyGrowth.Api.Persistence;
using Testcontainers.MsSql;

namespace MoneyGrowth.IntegrationTests;

public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (!string.Equals(
            Environment.GetEnvironmentVariable("RUN_SQLSERVER_TESTS"),
            "true",
            StringComparison.OrdinalIgnoreCase))
        {
            Skip = "Set RUN_SQLSERVER_TESTS=true to run SQL Server Testcontainers tests.";
        }
    }
}

public sealed class SqlServerTestDatabase : IAsyncDisposable
{
    private SqlServerTestDatabase(MsSqlContainer container, string connectionString)
    {
        Container = container;
        ConnectionString = connectionString;
    }

    private MsSqlContainer Container { get; }
    public string ConnectionString { get; }

    public static async Task<SqlServerTestDatabase> CreateAsync()
    {
        var container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest")
            .WithPassword("MoneyGrowth-Test!2026Strong")
            .Build();
        await container.StartAsync();

        string databaseName = $"MoneyGrowth_{Guid.CreateVersion7():N}";
        await using var master = new SqlConnection(container.GetConnectionString());
        await master.OpenAsync();
        await using SqlCommand createDatabase = master.CreateCommand();
        createDatabase.CommandText = $"CREATE DATABASE [{databaseName}]";
        await createDatabase.ExecuteNonQueryAsync();

        var builder = new SqlConnectionStringBuilder(container.GetConnectionString())
        {
            InitialCatalog = databaseName
        };
        return new SqlServerTestDatabase(container, builder.ConnectionString);
    }

    public async ValueTask DisposeAsync()
    {
        await Container.DisposeAsync();
    }
}

public sealed class SqlServerApiFactory(string connectionString)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Jwt:Key"] =
                        "integration-tests-signing-key-0123456789-abcdefghijklmnopqrstuvwxyz",
                    ["RateLimiting:GlobalPermitLimit"] = "1000000",
                    ["RateLimiting:AuthPermitLimit"] = "1000000"
                });
        });
        builder.ConfigureTestServices(services =>
        {
            services.AddAppDbContext(options => options.UseSqlServer(
                connectionString,
                sqlServer => sqlServer.EnableRetryOnFailure()));
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        IHost host = base.CreateHost(builder);
        using IServiceScope scope = host.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.MigrateAsync().GetAwaiter().GetResult();
        DbSeeder.SeedAsync(scope.ServiceProvider).GetAwaiter().GetResult();
        return host;
    }
}
