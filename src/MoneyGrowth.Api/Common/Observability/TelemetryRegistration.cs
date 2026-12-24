using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Microsoft.Extensions.Options;

namespace MoneyGrowth.Api.Common.Observability;

public static class TelemetryRegistration
{
    public static IServiceCollection AddConfiguredTelemetry(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.AddSingleton<IValidateOptions<TelemetrySettings>, TelemetrySettingsValidator>();
        services.AddOptions<TelemetrySettings>()
            .Bind(configuration.GetSection(TelemetrySettings.SectionName))
            .ValidateOnStart();

        TelemetrySettings settings =
            configuration.GetSection(TelemetrySettings.SectionName).Get<TelemetrySettings>() ?? new();
        if (!settings.Enabled || string.IsNullOrWhiteSpace(settings.OtlpEndpoint))
        {
            return services;
        }

        string endpointValue = settings.OtlpEndpoint;
        Uri endpoint = new(endpointValue, UriKind.Absolute);
        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService("MoneyGrowth.Api"))
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddSource("Microsoft.EntityFrameworkCore")
                .AddProcessor(new PrivacyActivityProcessor())
                .AddOtlpExporter(options =>
                {
                    options.Endpoint = endpoint;
                    options.Headers = settings.OtlpHeaders;
                }))
            .WithMetrics(metrics => metrics
                .AddMeter(MoneyGrowthMetrics.MeterName)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddOtlpExporter(options =>
                {
                    options.Endpoint = endpoint;
                    options.Headers = settings.OtlpHeaders;
                }));

        return services;
    }
}
