using Microsoft.Extensions.Options;

namespace MoneyGrowth.Api.Common.Observability;

public sealed class TelemetrySettings
{
    public const string SectionName = "Telemetry";

    public bool Enabled { get; set; }
    public string? OtlpEndpoint { get; set; }
    public string? OtlpHeaders { get; set; }
    public bool AllowInsecure { get; set; }
}

public sealed class TelemetrySettingsValidator(IHostEnvironment environment)
    : IValidateOptions<TelemetrySettings>
{
    public ValidateOptionsResult Validate(string? name, TelemetrySettings options)
    {
        if (string.IsNullOrWhiteSpace(options.OtlpEndpoint))
        {
            return ValidateOptionsResult.Success;
        }

        if (!Uri.TryCreate(options.OtlpEndpoint, UriKind.Absolute, out Uri? endpoint) ||
            endpoint.Scheme is not ("http" or "https"))
        {
            return ValidateOptionsResult.Fail("Telemetry:OtlpEndpoint must be an absolute http or https URL.");
        }

        if (environment.IsProduction() &&
            endpoint.Scheme != Uri.UriSchemeHttps &&
            !options.AllowInsecure)
        {
            return ValidateOptionsResult.Fail(
                "Telemetry:OtlpEndpoint must use https in Production unless Telemetry:AllowInsecure is true.");
        }

        return ValidateOptionsResult.Success;
    }
}
