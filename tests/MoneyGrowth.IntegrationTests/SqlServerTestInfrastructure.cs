using System.Globalization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MoneyGrowth.Api.Persistence;
using Testcontainers.MsSql;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace MoneyGrowth.IntegrationTests;

/// <summary>
/// A fact that needs a real SQL Server. Every use automatically carries the <c>Category=SqlServer</c> trait,
/// which is what CI filters on.
/// </summary>
[TraitDiscoverer(
    "MoneyGrowth.IntegrationTests." + nameof(SqlServerTraitDiscoverer),
    "MoneyGrowth.IntegrationTests")]
[AttributeUsage(AttributeTargets.Method)]
public sealed class SqlServerFactAttribute : FactAttribute, ITraitAttribute
{
    public SqlServerFactAttribute()
    {
        if (!string.Equals(
            Environment.GetEnvironmentVariable("RUN_SQLSERVER_TESTS"),
            "true",
            StringComparison.OrdinalIgnoreCase))
        {
            Skip = "Set RUN_SQLSERVER_TESTS=true to run SQL Server tests (Testcontainers, or an existing " +
                "instance through SQLSERVER_TEST_CONNECTION).";
        }
    }
}

public sealed class SqlServerTraitDiscoverer : ITraitDiscoverer
{
    public IEnumerable<KeyValuePair<string, string>> GetTraits(IAttributeInfo traitAttribute)
    {
        yield return new KeyValuePair<string, string>("Category", "SqlServer");
    }
}

/// <summary>
/// A fresh, uniquely named, empty database. It lives in a Testcontainers instance by default, or on the existing
/// instance named by the admin connection string in <c>SQLSERVER_TEST_CONNECTION</c>, where it is dropped on
/// disposal. Migrations are applied by <see cref="SqlServerApiFactory"/> or by the test itself.
/// </summary>
public sealed class SqlServerTestDatabase : IAsyncDisposable
{
    private const string ConnectionVariable = "SQLSERVER_TEST_CONNECTION";

    private readonly MsSqlContainer? _container;
    private readonly string _adminConnectionString;
    private readonly string _databaseName;

    private SqlServerTestDatabase(
        MsSqlContainer? container,
        string adminConnectionString,
        string databaseName)
    {
        _container = container;
        _adminConnectionString = adminConnectionString;
        _databaseName = databaseName;
        ConnectionString = new SqlConnectionStringBuilder(adminConnectionString)
        {
            InitialCatalog = databaseName,
            // The deployed connection strings do not enable MARS, so tests must never depend on it.
            MultipleActiveResultSets = false
        }.ConnectionString;
    }

    public string ConnectionString { get; }

    public static async Task<SqlServerTestDatabase> CreateAsync()
    {
        string? existingInstance = Environment.GetEnvironmentVariable(ConnectionVariable);
        MsSqlContainer? container = null;
        if (string.IsNullOrWhiteSpace(existingInstance))
        {
            container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest")
                .WithPassword("MoneyGrowth-Test!2026Strong")
                .Build();
            await container.StartAsync();
        }

        string adminConnectionString = new SqlConnectionStringBuilder(
            container?.GetConnectionString() ?? existingInstance)
        {
            InitialCatalog = "master"
        }.ConnectionString;
        string databaseName = $"MoneyGrowth_Test_{Guid.CreateVersion7():N}";
        await ExecuteAdminCommandAsync(adminConnectionString, $"CREATE DATABASE [{databaseName}]");
        return new SqlServerTestDatabase(container, adminConnectionString, databaseName);
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
            return;
        }

        // Only the uniquely named database created above is ever dropped.
        await ExecuteAdminCommandAsync(
            _adminConnectionString,
            $"ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
            $"DROP DATABASE [{_databaseName}];");
    }

    private static async Task ExecuteAdminCommandAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using SqlCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync();
    }
}

public sealed class SqlServerApiFactory(
    string connectionString,
    TimeProvider? timeProvider = null,
    int? accountSecurityPermitLimit = null,
    int? reportExportPermitLimit = null,
    ILoggerProvider? loggerProvider = null,
    int? reportViewPermitLimit = null)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["Jwt:Key"] =
                    "integration-tests-signing-key-0123456789-abcdefghijklmnopqrstuvwxyz",
                ["RateLimiting:GlobalPermitLimit"] = "1000000",
                ["RateLimiting:AuthPermitLimit"] = "1000000"
            };
            if (accountSecurityPermitLimit is { } permitLimit)
            {
                settings["RateLimiting:AccountSecurityPermitLimit"] =
                    permitLimit.ToString(CultureInfo.InvariantCulture);
            }

            if (reportExportPermitLimit is { } reportPermitLimit)
            {
                settings["RateLimiting:ReportExportPermitLimit"] =
                    reportPermitLimit.ToString(CultureInfo.InvariantCulture);
            }

            if (reportViewPermitLimit is { } viewPermitLimit)
            {
                settings["RateLimiting:ReportViewPermitLimit"] =
                    viewPermitLimit.ToString(CultureInfo.InvariantCulture);
            }

            configuration.AddInMemoryCollection(settings);
        });
        builder.ConfigureTestServices(services =>
        {
            services.AddAppDbContext(options => options.UseSqlServer(
                connectionString,
                sqlServer => sqlServer.EnableRetryOnFailure()));
            if (timeProvider is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(timeProvider);
            }

            if (loggerProvider is not null)
            {
                services.AddCapturedLogging(loggerProvider);
            }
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
