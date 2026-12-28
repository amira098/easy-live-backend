using System.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Middleware;
using MoneyGrowth.Api.Common.Observability;
using MoneyGrowth.Api.Persistence;
using OpenTelemetry.Trace;

namespace MoneyGrowth.UnitTests;

public sealed class ObservabilityAndConfigurationTests
{
    [Fact]
    public void TelemetryExport_IsOptInAndRequiresBothSwitchAndEndpoint()
    {
        AssertNoTracerProvider(new Dictionary<string, string?>());
        AssertNoTracerProvider(new Dictionary<string, string?>
        {
            ["Telemetry:Enabled"] = "true"
        });
        AssertNoTracerProvider(new Dictionary<string, string?>
        {
            ["Telemetry:OtlpEndpoint"] = "https://collector.example.test:4317"
        });
    }

    [Fact]
    public void InvalidTelemetryEndpoint_FailsOptionsValidation()
    {
        var environment = new TestHostEnvironment { EnvironmentName = Environments.Production };
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(environment);
        services.AddConfiguredTelemetry(
            Configuration(new Dictionary<string, string?>
            {
                ["Telemetry:OtlpEndpoint"] = "relative/path"
            }),
            environment);

        using ServiceProvider provider = services.BuildServiceProvider();
        Assert.Throws<OptionsValidationException>(() =>
        {
            _ = provider.GetRequiredService<IOptions<TelemetrySettings>>().Value;
        });
    }

    [Fact]
    public void TelemetrySpanPrivacy_RemovesAuthAndQueryValuesAndUsesRouteTemplate()
    {
        const string secret = "never-log-this-secret";
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/cards/private-card-id";
        context.Request.QueryString = new QueryString($"?token={secret}");
        context.Request.Headers.Authorization = $"Bearer {secret}";

        using var activity = new Activity("GET /api/cards/private-card-id");
        activity.SetTag("http.route", "/api/cards/{id}");
        activity.SetTag("http.request.method", "GET");
        activity.SetTag("url.path", context.Request.Path.Value);
        activity.SetTag("url.query", context.Request.QueryString.Value);
        activity.SetTag("http.request.header.authorization", context.Request.Headers.Authorization.ToString());
        activity.Start();

        var processor = new PrivacyActivityProcessor();
        processor.OnStart(activity);
        processor.OnEnd(activity);

        Assert.Equal("GET /api/cards/{id}", activity.DisplayName);
        Assert.DoesNotContain(secret, activity.DisplayName, StringComparison.Ordinal);
        Assert.DoesNotContain(
            activity.TagObjects,
            tag => tag.Value?.ToString()?.Contains(secret, StringComparison.Ordinal) == true);
        Assert.Equal("/api/cards/{id}", activity.GetTagItem("url.path"));
    }

    [Fact]
    public void RequestLogPath_RedactsDeviceTokenWhenRouteMetadataIsUnavailable()
    {
        const string token = "private-device-token";
        var context = new DefaultHttpContext();
        context.Request.Path = $"/api/devices/{token}";

        string safePath = RequestLogPrivacy.GetSafeRequestPath(context);

        Assert.Equal("/api/devices/{token}", safePath);
        Assert.DoesNotContain(token, safePath, StringComparison.Ordinal);
    }

    [Fact]
    public void ProductionConfiguration_FailsFastWhenRequiredSecretsAreMissingOrWeak()
    {
        var environment = new TestHostEnvironment { EnvironmentName = Environments.Production };
        IConfiguration missing = Configuration(new Dictionary<string, string?>());
        Assert.Throws<InvalidOperationException>(() => ProductionConfiguration.Validate(missing, environment));

        IConfiguration weak = Configuration(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = "development-signing-key-that-is-long-but-weak",
            ["ConnectionStrings:DefaultConnection"] =
                "Server=tcp:db.example.test,1433;Database=MoneyGrowth;User ID=api;Password=Strong-Database-Password-1!;Encrypt=True;TrustServerCertificate=False",
            ["Seed:AdminEmail"] = "admin@example.test",
            ["Seed:AdminPassword"] = "WeakPassword123!"
        });
        Assert.Throws<InvalidOperationException>(() => ProductionConfiguration.Validate(weak, environment));
    }

    [Fact]
    public void ProductionConfiguration_AcceptsStrongSecretProviderValues()
    {
        var environment = new TestHostEnvironment { EnvironmentName = Environments.Production };
        IConfiguration configuration = Configuration(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = "kL4!mN8#pQ2@rS6%vW0&xY3*zA7+bcD9",
            ["ConnectionStrings:DefaultConnection"] =
                "Server=tcp:db.example.test,1433;Database=MoneyGrowth;User ID=api;Password=Strong-Database-Password-1!;Encrypt=True;TrustServerCertificate=False",
            ["Seed:AdminEmail"] = "admin@example.test",
            ["Seed:AdminPassword"] = "Strong-Admin-Password-2026!"
        });

        ProductionConfiguration.Validate(configuration, environment);
    }

    [Fact]
    public void ProductionConfiguration_RejectsInvalidResetPasswordUrl()
    {
        var environment = new TestHostEnvironment { EnvironmentName = Environments.Production };
        IConfiguration configuration = Configuration(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = "kL4!mN8#pQ2@rS6%vW0&xY3*zA7+bcD9",
            ["ConnectionStrings:DefaultConnection"] =
                "Server=tcp:db.example.test,1433;Database=MoneyGrowth;User ID=api;Password=Strong-Database-Password-1!;Encrypt=True;TrustServerCertificate=False",
            ["Seed:AdminEmail"] = "admin@example.test",
            ["Seed:AdminPassword"] = "Strong-Admin-Password-2026!",
            ["Auth:PasswordResetEnabled"] = "true",
            ["Auth:ResetPasswordUrlTemplate"] =
                "http://example.test/reset?userId={userId}&token={token}",
            ["Auth:AllowedResetPasswordHosts"] = "example.test"
        });

        Assert.Throws<InvalidOperationException>(() =>
            ProductionConfiguration.Validate(configuration, environment));
    }

    [Fact]
    public void EmailSenderConfiguration_RegistersConsoleOnlyInDevelopmentAndTesting()
    {
        foreach (string environmentName in new[] { Environments.Development, "Testing" })
        {
            var environment = new TestHostEnvironment { EnvironmentName = environmentName };
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IHostEnvironment>(environment);
            services.AddConfiguredEmailSender(environment);
            using ServiceProvider provider = services.BuildServiceProvider();
            Assert.Single(provider.GetServices<IEmailSender>());
            Assert.IsType<ConsoleEmailSender>(
                provider.GetRequiredService<IEmailSender>());
        }

        var production = new TestHostEnvironment { EnvironmentName = Environments.Production };
        var productionServices = new ServiceCollection();
        productionServices.AddSingleton<IHostEnvironment>(production);
        productionServices.AddConfiguredEmailSender(production);
        using ServiceProvider productionProvider = productionServices.BuildServiceProvider();
        Assert.DoesNotContain(
            productionProvider.GetServices<IEmailSender>(),
            sender => sender is ConsoleEmailSender);
        Assert.IsType<DisabledEmailSender>(productionProvider.GetRequiredService<IEmailSender>());
    }

    [Fact]
    public void EmailSenderConfiguration_FailsFastWithoutRealSenderInProduction()
    {
        var environment = new TestHostEnvironment { EnvironmentName = Environments.Production };
        var settings = new AuthSettings { RequireConfirmedEmail = true };
        var noSender = new ServiceCollection();
        Assert.Throws<InvalidOperationException>(() =>
            EmailSenderConfiguration.Validate(noSender, settings, environment));

        var services = new ServiceCollection();
        services.AddSingleton<IEmailSender, TestEmailSender>();
        EmailSenderConfiguration.Validate(services, settings, environment);
    }

    [Fact]
    public void AuthTokenProviderOptions_UseExpectedLifetimes()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(
            Configuration(new Dictionary<string, string?>()));
        services.AddDbContext<AppDbContext>(options =>
            options.UseSqlServer(
                "Server=tcp:localhost,1433;Database=MoneyGrowth;User ID=test;Password=Strong!Password1;Encrypt=True;TrustServerCertificate=False"));
        services.AddAuth();
        using ServiceProvider provider = services.BuildServiceProvider();
        IOptions<EmailConfirmationTokenProviderOptions> confirmationOptions =
            provider.GetRequiredService<IOptions<EmailConfirmationTokenProviderOptions>>();
        IOptions<PasswordResetTokenProviderOptions> resetOptions =
            provider.GetRequiredService<IOptions<PasswordResetTokenProviderOptions>>();

        Assert.Equal(TimeSpan.FromHours(24), confirmationOptions.Value.TokenLifespan);
        Assert.Equal(TimeSpan.FromHours(1), resetOptions.Value.TokenLifespan);
    }

    private static void AssertNoTracerProvider(Dictionary<string, string?> values)
    {
        var environment = new TestHostEnvironment { EnvironmentName = Environments.Development };
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(environment);
        services.AddConfiguredTelemetry(Configuration(values), environment);

        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(TracerProvider));
    }

    private static IConfiguration Configuration(Dictionary<string, string?> values)
        => new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "MoneyGrowth.UnitTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class TestEmailSender : IEmailSender
    {
        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }
}
