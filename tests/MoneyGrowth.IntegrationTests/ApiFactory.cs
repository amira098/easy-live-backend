using System.Globalization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MoneyGrowth.Api.Auth;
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
    private IEmailSender? TestEmailSender { get; set; }
    private IAccountSecurityRateLimiter? TestAccountSecurityRateLimiter { get; set; }
    private IAuthDelay? TestAuthDelay { get; set; }
    private ILoggerProvider? TestLoggerProvider { get; set; }
    private bool? RequireConfirmedEmail { get; set; }
    private bool? PasswordResetEnabled { get; set; }
    private int? AuthPermitLimit { get; set; }
    private int? AccountSecurityPermitLimit { get; set; }
    private int? StaffAccountPermitLimit { get; set; }
    private TimeSpan? PasswordResetTokenLifespan { get; set; }
    private bool _hostCreated;

    public void ConfigureTestSettings(
        int? csvMaxRows = null,
        int? reportExportPermitLimit = null,
        int? expiryGraceHours = null,
        int? readRetentionDays = null,
        TimeProvider? timeProvider = null,
        IEmailSender? emailSender = null,
        IAccountSecurityRateLimiter? accountSecurityRateLimiter = null,
        IAuthDelay? authDelay = null,
        ILoggerProvider? loggerProvider = null,
        bool? requireConfirmedEmail = null,
        bool? passwordResetEnabled = null,
        int? authPermitLimit = null,
        int? accountSecurityPermitLimit = null,
        TimeSpan? passwordResetTokenLifespan = null,
        int? staffAccountPermitLimit = null)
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
        TestEmailSender = emailSender;
        TestAccountSecurityRateLimiter = accountSecurityRateLimiter;
        TestAuthDelay = authDelay;
        TestLoggerProvider = loggerProvider;
        RequireConfirmedEmail = requireConfirmedEmail;
        PasswordResetEnabled = passwordResetEnabled;
        AuthPermitLimit = authPermitLimit;
        AccountSecurityPermitLimit = accountSecurityPermitLimit;
        PasswordResetTokenLifespan = passwordResetTokenLifespan;
        StaffAccountPermitLimit = staffAccountPermitLimit;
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
            if (AuthPermitLimit is { } authPermitLimit)
            {
                settings["RateLimiting:AuthPermitLimit"] =
                    authPermitLimit.ToString(CultureInfo.InvariantCulture);
            }

            if (AccountSecurityPermitLimit is { } accountSecurityPermitLimit)
            {
                settings["RateLimiting:AccountSecurityPermitLimit"] =
                    accountSecurityPermitLimit.ToString(CultureInfo.InvariantCulture);
            }

            if (StaffAccountPermitLimit is { } staffAccountPermitLimit)
            {
                string limit = staffAccountPermitLimit.ToString(CultureInfo.InvariantCulture);
                settings["RateLimiting:AdminStaffAccountPermitLimit"] = limit;
                settings["RateLimiting:ProviderStaffAccountPermitLimit"] = limit;
            }

            if (RequireConfirmedEmail is { } requireConfirmedEmail)
            {
                settings["Auth:RequireConfirmedEmail"] =
                    requireConfirmedEmail.ToString();
            }

            if (PasswordResetEnabled is { } passwordResetEnabled)
            {
                settings["Auth:PasswordResetEnabled"] =
                    passwordResetEnabled.ToString();
            }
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

            if (TestEmailSender is not null)
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton(TestEmailSender);
            }

            if (TestAccountSecurityRateLimiter is not null)
            {
                services.RemoveAll<IAccountSecurityRateLimiter>();
                services.AddSingleton(TestAccountSecurityRateLimiter);
            }

            if (TestAuthDelay is not null)
            {
                services.RemoveAll<IAuthDelay>();
                services.AddSingleton(TestAuthDelay);
            }

            if (TestLoggerProvider is not null)
            {
                services.AddCapturedLogging(TestLoggerProvider);
            }

            if (PasswordResetTokenLifespan is { } tokenLifespan)
            {
                services.Configure<PasswordResetTokenProviderOptions>(
                    options => options.TokenLifespan = tokenLifespan);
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

internal static class CapturedLoggingExtensions
{
    /// <summary>
    /// Serilog's logger factory ignores registered <see cref="ILoggerProvider"/>s, so the factory itself has to be
    /// replaced for a test to see any log message.
    /// </summary>
    public static void AddCapturedLogging(this IServiceCollection services, ILoggerProvider provider)
    {
        services.RemoveAll<ILoggerFactory>();
        services.AddSingleton<ILoggerFactory>(_ => LoggerFactory.Create(logging =>
            logging.SetMinimumLevel(LogLevel.Trace).AddProvider(provider)));
    }
}

/// <summary>One shared factory (and therefore one host) for all integration tests.</summary>
[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}
