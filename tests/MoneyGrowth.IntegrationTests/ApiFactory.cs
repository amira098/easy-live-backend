using System.Globalization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

/// <summary>
/// Hosts the real API on a shared in-memory SQLite database. NOTE: SQLite is not SQL Server; behaviour that depends
/// on the provider (collations, concurrency tokens, SQL translation) needs Testcontainers.MsSql, see the README.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    // An in-memory SQLite database lives only as long as its connection, so keep one open for the factory's lifetime.
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public ApiFactory()
    {
        _connection.Open();
    }

    private int? CsvMaxRows { get; set; }
    private int? ReportExportPermitLimit { get; set; }
    private int? ExpiryGraceHours { get; set; }
    private int? ReadRetentionDays { get; set; }
    private TimeProvider? TestTimeProvider { get; set; }
    private bool _hostCreated;

    public void ConfigureTestSettings(
        int? csvMaxRows = null,
        int? reportExportPermitLimit = null,
        int? expiryGraceHours = null,
        int? readRetentionDays = null,
        TimeProvider? timeProvider = null)
    {
        if (_hostCreated)
        {
            throw new InvalidOperationException("Test settings must be configured before the host is created.");
        }

        CsvMaxRows = csvMaxRows;
        ReportExportPermitLimit = reportExportPermitLimit;
        ExpiryGraceHours = expiryGraceHours;
        ReadRetentionDays = readRetentionDays;
        TestTimeProvider = timeProvider;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["Jwt:Key"] = "integration-tests-signing-key-0123456789-abcdefghijklmnopqrstuvwxyz",
                ["RateLimiting:GlobalPermitLimit"] = "1000000",
                ["RateLimiting:AuthPermitLimit"] = "1000000"
            };
            if (CsvMaxRows is { } csvMaxRows)
            {
                settings["Reports:CsvMaxRows"] = csvMaxRows.ToString(CultureInfo.InvariantCulture);
            }

            if (ReportExportPermitLimit is { } permitLimit)
            {
                settings["RateLimiting:ReportExportPermitLimit"] =
                    permitLimit.ToString(CultureInfo.InvariantCulture);
            }

            if (ExpiryGraceHours is { } expiryGraceHours)
            {
                settings["Notifications:ExpiryGraceHours"] =
                    expiryGraceHours.ToString(CultureInfo.InvariantCulture);
            }

            if (ReadRetentionDays is { } readRetentionDays)
            {
                settings["Notifications:ReadRetentionDays"] =
                    readRetentionDays.ToString(CultureInfo.InvariantCulture);
            }

            configuration.AddInMemoryCollection(settings);
        });

        builder.ConfigureTestServices(services =>
        {
            services.AddAppDbContext(options => options.UseSqlite(_connection));
            if (TestTimeProvider is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(TestTimeProvider);
            }
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        IHost host = base.CreateHost(builder);
        _hostCreated = true;

        using IServiceScope scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
        DbSeeder.SeedAsync(scope.ServiceProvider).GetAwaiter().GetResult();

        return host;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _connection.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>One shared factory (and therefore one host) for all integration tests.</summary>
[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}
