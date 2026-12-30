using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.OpenApi;
using Serilog;
using System.Net;
using System.Text.Json.Serialization;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.BackgroundJobs;
using MoneyGrowth.Api.Common.DatabaseCommands;
using MoneyGrowth.Api.Common.HealthChecks;
using MoneyGrowth.Api.Payments;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Middleware;
using MoneyGrowth.Api.Common.Observability;
using MoneyGrowth.Api.Common.Security;
using MoneyGrowth.Api.Features.Redemptions;
using MoneyGrowth.Api.Features.Settlements;
using MoneyGrowth.Api.Features.AdminDashboard;
using MoneyGrowth.Api.Features.Notifications;
using MoneyGrowth.Api.Features.Staff;
using MoneyGrowth.Api.Persistence;

var builder = WebApplication.CreateBuilder(args);
ProductionConfiguration.Validate(builder.Configuration, builder.Environment);

// ---------------------------------------------------------------------------------------------
// Logging. Configured from the "Serilog" section. Do NOT use CreateBootstrapLogger here: it breaks
// tests that create several WebApplicationFactory instances.
// ---------------------------------------------------------------------------------------------
builder.Host.UseSerilog((context, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext());

// ---------------------------------------------------------------------------------------------
// Services. Test overrides are configured before host creation and remain authoritative.
// ---------------------------------------------------------------------------------------------
builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
        context.ProblemDetails.Extensions["correlationId"] = context.HttpContext.TraceIdentifier;
});
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddValidatorsFromAssemblyContaining<Program>();
builder.Services.AddEndpoints(typeof(Program).Assembly);

builder.Services.AddCorsFromConfiguration();
builder.Services.AddRateLimiting();
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

    foreach (string address in builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [])
    {
        if (IPAddress.TryParse(address, out IPAddress? proxy))
        {
            options.KnownProxies.Add(proxy);
        }
    }
});
builder.Services.AddHostedService<ExpiredRefreshTokenCleanupService>();
builder.Services.AddSingleton<ExpiringCardNotificationJob>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<ExpiringCardNotificationJob>());
builder.Services.AddSingleton<CardExpiryJob>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<CardExpiryJob>());
builder.Services.AddSingleton<ReadNotificationCleanupService>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<ReadNotificationCleanupService>());
builder.Services.AddScoped<IPaymentProvider, ManualPaymentProvider>();
builder.Services.AddScoped<IRedemptionService, RedemptionService>();
builder.Services.AddSingleton<ISettlementValueCalculator, SettlementValueCalculator>();
builder.Services.AddScoped<IProviderPortalService, ProviderPortalService>();
builder.Services.AddScoped<ISettlementService, SettlementService>();
builder.Services.AddScoped<IRedemptionReversalService, RedemptionReversalService>();
builder.Services.AddScoped<IAdminReportingService, AdminReportingService>();
builder.Services.AddScoped<IDashboardSectionService, DashboardSectionService>();
builder.Services.AddScoped<IAdminUserService, AdminUserService>();
builder.Services.AddScoped<IStaffAccountService, StaffAccountService>();
builder.Services.AddScoped<IAdminAuditLogService, AdminAuditLogService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<IDeviceTokenService, DeviceTokenService>();
builder.Services.AddScoped<INotificationDeliveryService, NotificationDeliveryService>();
builder.Services.AddScoped<IPushSender, LoggingPushSender>();
builder.Services.AddSingleton<MoneyGrowthMetrics>();
builder.Services
    .AddOptions<NotificationSettings>()
    .Bind(builder.Configuration.GetSection(NotificationSettings.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddConfiguredTelemetry(builder.Configuration, builder.Environment);
builder.Services
    .AddOptions<ReportsSettings>()
    .Bind(builder.Configuration.GetSection("Reports"))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter the JWT bearer token."
    });

    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecuritySchemeReference("Bearer", document, null),
            []
        }
    });
});

// The integration tests (environment "Testing") register their own SQLite provider.
if (!builder.Environment.IsEnvironment("Testing"))
{
    builder.Services.AddAppDbContext(options =>
    {
        string? connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:DefaultConnection is not configured (set ConnectionStrings__DefaultConnection).");
        }

        options.UseSqlServer(connectionString, sqlServer => sqlServer.EnableRetryOnFailure());
    });
}

builder.Services.AddAuth();
builder.Services.AddConfiguredEmailSender(builder.Environment);
EmailSenderConfiguration.Validate(
    builder.Services,
    builder.Configuration.GetSection(AuthSettings.SectionName).Get<AuthSettings>() ?? new AuthSettings(),
    builder.Environment);

var app = builder.Build();
TelemetrySettings telemetrySettings = app.Services.GetRequiredService<
    Microsoft.Extensions.Options.IOptions<TelemetrySettings>>().Value;
if (telemetrySettings.Enabled && string.IsNullOrWhiteSpace(telemetrySettings.OtlpEndpoint))
{
    app.Logger.LogWarning("Telemetry is enabled but no OTLP endpoint is configured; telemetry export remains disabled.");
}

if (Program.IsDatabaseCommandModeEnabled(app.Environment))
{
    DatabaseCommand? command = DatabaseCommandParser.Parse(args);
    if (command is not null)
    {
        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        await DatabaseCommandExecutor.ExecuteAsync(command, scope.ServiceProvider);

        if (command.Kind == DatabaseCommandKind.Migrate)
        {
            app.Logger.LogInformation("Database migrations completed.");
        }
        else
        {
            app.Logger.LogInformation("Generated an idempotent database migration script.");
        }

        return;
    }
}

// ---------------------------------------------------------------------------------------------
// Pipeline. Order matters.
// ---------------------------------------------------------------------------------------------
app.UseForwardedHeaders();
app.UseRouting();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseSerilogRequestLogging(options =>
{
    options.EnrichDiagnosticContext = (diagnosticContext, context) =>
        diagnosticContext.Set("RequestPath", RequestLogPrivacy.GetSafeRequestPath(context));
});
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseMiddleware<SecurityHeadersMiddleware>();

if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"))
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseCors();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.UseAuthentication();
app.UseMiddleware<PasswordChangeRequiredMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false,
    ResponseWriter = WriteSafeHealthStatusAsync
}).AllowAnonymous()
  .WithName("HealthLive")
  .WithSummary("Check process liveness")
  .WithDescription("Returns a generic liveness status and performs no database check.");
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
    ResponseWriter = WriteSafeHealthStatusAsync
}).AllowAnonymous()
  .WithName("HealthReady")
  .WithSummary("Check application readiness")
  .WithDescription("Checks database readiness and returns a generic status.");
app.MapHealthChecks("/health", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
    ResponseWriter = WriteSafeHealthStatusAsync
}).AllowAnonymous()
  .WithName("Health")
  .WithSummary("Check application readiness")
  .WithDescription("Alias readiness endpoint that checks database readiness.");
app.MapEndpoints();

await app.InitializeDatabaseAsync();

await app.RunAsync();

static Task WriteSafeHealthStatusAsync(HttpContext context, Microsoft.Extensions.Diagnostics.HealthChecks.HealthReport report)
{
    context.Response.ContentType = "text/plain";
    return context.Response.WriteAsync(report.Status.ToString());
}

// Required so WebApplicationFactory<Program> can see the entry point from the test projects.
public partial class Program
{
    public static bool IsDatabaseCommandModeEnabled(IHostEnvironment environment)
        => !environment.IsEnvironment("Testing");
}
