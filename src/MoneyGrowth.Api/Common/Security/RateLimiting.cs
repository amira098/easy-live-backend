using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace MoneyGrowth.Api.Common.Security;

public static class RateLimitPolicies
{
    /// <summary>Stricter policy for anonymous authentication endpoints.</summary>
    public const string Auth = "auth";
    public const string Cashier = "cashier";
    /// <summary>Per-admin limits for the dashboard and reports: strict for CSV exports, higher for JSON views.</summary>
    public const string AdminReports = "admin-reports";
    /// <summary>Staff account creation, counted per administrator.</summary>
    public const string AdminStaffAccounts = "admin-staff-accounts";
    /// <summary>Staff account creation, counted per provider (each provider has one owner account).</summary>
    public const string ProviderStaffAccounts = "provider-staff-accounts";
}

public sealed class RateLimitingSettings
{
    public const string SectionName = "RateLimiting";

    [Range(1, int.MaxValue)]
    public int GlobalPermitLimit { get; set; } = 100;

    [Range(1, int.MaxValue)]
    public int GlobalWindowSeconds { get; set; } = 60;

    [Range(1, int.MaxValue)]
    public int AuthPermitLimit { get; set; } = 10;

    [Range(1, int.MaxValue)]
    public int AuthWindowSeconds { get; set; } = 60;

    [Range(1, int.MaxValue)]
    public int AccountSecurityPermitLimit { get; set; } = 5;

    [Range(1, int.MaxValue)]
    public int AccountSecurityWindowSeconds { get; set; } = 60;

    [Range(1, int.MaxValue)]
    public int CashierPermitLimit { get; set; } = 30;

    [Range(1, int.MaxValue)]
    public int CashierWindowSeconds { get; set; } = 60;

    [Range(1, int.MaxValue)]
    public int ReportViewPermitLimit { get; set; } = 60;

    [Range(1, int.MaxValue)]
    public int ReportViewWindowSeconds { get; set; } = 60;

    [Range(1, int.MaxValue)]
    public int ReportExportPermitLimit { get; set; } = 10;

    [Range(1, int.MaxValue)]
    public int ReportExportWindowSeconds { get; set; } = 60;

    [Range(1, int.MaxValue)]
    public int AdminStaffAccountPermitLimit { get; set; } = 60;

    [Range(1, int.MaxValue)]
    public int AdminStaffAccountWindowSeconds { get; set; } = 3600;

    [Range(1, int.MaxValue)]
    public int ProviderStaffAccountPermitLimit { get; set; } = 20;

    [Range(1, int.MaxValue)]
    public int ProviderStaffAccountWindowSeconds { get; set; } = 3600;
}

public static class RateLimitingExtensions
{
    /// <summary>
    /// Global per-IP fixed window plus dedicated auth and cashier policies. Settings are bound lazily through
    /// <see cref="IOptions{TOptions}"/> so tests and environments can override configuration.
    /// </summary>
    public static IServiceCollection AddRateLimiting(this IServiceCollection services)
    {
        services.AddOptions<RateLimitingSettings>()
            .BindConfiguration(RateLimitingSettings.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddRateLimiter(_ => { });

        services.AddOptions<RateLimiterOptions>()
            .Configure<IOptions<RateLimitingSettings>>((options, settingsAccessor) =>
            {
                RateLimitingSettings settings = settingsAccessor.Value;

                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

                options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        GetClientKey(context),
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = settings.GlobalPermitLimit,
                            Window = TimeSpan.FromSeconds(settings.GlobalWindowSeconds),
                            QueueLimit = 0
                        }));

                options.AddPolicy(RateLimitPolicies.Cashier, context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        GetAuthenticatedUserKey(context),
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = settings.CashierPermitLimit,
                            Window = TimeSpan.FromSeconds(settings.CashierWindowSeconds),
                            QueueLimit = 0
                        }));

                options.AddPolicy(RateLimitPolicies.Auth, context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        GetClientKey(context),
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = settings.AuthPermitLimit,
                            Window = TimeSpan.FromSeconds(settings.AuthWindowSeconds),
                            QueueLimit = 0
                        }));

                options.AddPolicy(RateLimitPolicies.AdminReports, context =>
                {
                    bool isExport = IsCsvExport(context);
                    return RateLimitPartition.GetFixedWindowLimiter(
                        (isExport ? "export:" : "view:") + GetAuthenticatedUserKey(context),
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = isExport
                                ? settings.ReportExportPermitLimit
                                : settings.ReportViewPermitLimit,
                            Window = TimeSpan.FromSeconds(isExport
                                ? settings.ReportExportWindowSeconds
                                : settings.ReportViewWindowSeconds),
                            QueueLimit = 0
                        });
                });

                options.AddPolicy(RateLimitPolicies.AdminStaffAccounts, context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        GetAuthenticatedUserKey(context),
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = settings.AdminStaffAccountPermitLimit,
                            Window = TimeSpan.FromSeconds(settings.AdminStaffAccountWindowSeconds),
                            QueueLimit = 0
                        }));

                options.AddPolicy(RateLimitPolicies.ProviderStaffAccounts, context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        GetAuthenticatedUserKey(context),
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = settings.ProviderStaffAccountPermitLimit,
                            Window = TimeSpan.FromSeconds(settings.ProviderStaffAccountWindowSeconds),
                            QueueLimit = 0
                        }));

                options.OnRejected = async (rejected, _) =>
                {
                    HttpContext http = rejected.HttpContext;
                    http.Response.StatusCode = StatusCodes.Status429TooManyRequests;

                    if (rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter))
                    {
                        http.Response.Headers.RetryAfter =
                            ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                    }

                    var problemDetails = http.RequestServices.GetRequiredService<IProblemDetailsService>();
                    await problemDetails.TryWriteAsync(new ProblemDetailsContext
                    {
                        HttpContext = http,
                        ProblemDetails = new ProblemDetails
                        {
                            Status = StatusCodes.Status429TooManyRequests,
                            Title = "Too many requests",
                            Detail = "Rate limit exceeded. Try again later."
                        }
                    });
                };
            });

        return services;
    }

    // Behind a reverse proxy configure ForwardedHeaders so RemoteIpAddress is the real client (see README).
    private static string GetClientKey(HttpContext context)
        => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    // Must read "format" exactly as the report endpoints do (first value, case-insensitive), or exports could
    // be counted as views.
    private static bool IsCsvExport(HttpContext context)
        => string.Equals(
            context.Request.Query["format"].FirstOrDefault(),
            "csv",
            StringComparison.OrdinalIgnoreCase);

    private static string GetAuthenticatedUserKey(HttpContext context)
        => context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? context.User.FindFirst("sub")?.Value
            ?? "unauthenticated";
}
