using Microsoft.Data.SqlClient;
using MoneyGrowth.Api.Auth;

namespace MoneyGrowth.Api.Common.Observability;

public static class ProductionConfiguration
{
    public static void Validate(IConfiguration configuration, IHostEnvironment environment)
    {
        if (!environment.IsProduction())
        {
            return;
        }

        string? jwtKey = configuration["Jwt:Key"];
        if (IsWeakJwtKey(jwtKey))
        {
            throw new InvalidOperationException(
                "Production requires a strong secret in Jwt:Key (configure Jwt__Key through a secret provider).");
        }

        string? connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString) ||
            connectionString.Contains("REPLACE_", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Production requires ConnectionStrings:DefaultConnection from a secret provider.");
        }

        SqlConnectionStringBuilder sqlConnection;
        try
        {
            sqlConnection = new SqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidOperationException(
                "Production ConnectionStrings:DefaultConnection is not a valid SQL Server connection string.",
                exception);
        }

        if (string.IsNullOrWhiteSpace(sqlConnection.DataSource) ||
            sqlConnection.DataSource.Contains("(localdb)", StringComparison.OrdinalIgnoreCase) ||
            !sqlConnection.Encrypt ||
            sqlConnection.TrustServerCertificate)
        {
            throw new InvalidOperationException(
                "Production SQL Server configuration must specify a remote server and encrypted transport with certificate validation.");
        }

        string? adminEmail = configuration["Seed:AdminEmail"];
        string? adminPassword = configuration["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(adminEmail) || IsWeakAdminPassword(adminPassword))
        {
            throw new InvalidOperationException(
                "Production requires a strong Seed:AdminPassword and Seed:AdminEmail from a secret provider.");
        }

        ValidateAuth(configuration);
    }

    private static bool IsWeakJwtKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key) ||
            key.Length < 32 ||
            key.Contains("placeholder", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("development", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("integration-tests", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return key.Distinct().Count() < 12;
    }

    private static bool IsWeakAdminPassword(string? password)
        => string.IsNullOrWhiteSpace(password) ||
            password.Length < 16 ||
            !password.Any(char.IsUpper) ||
            !password.Any(char.IsLower) ||
            !password.Any(char.IsDigit) ||
            !password.Any(character => !char.IsLetterOrDigit(character)) ||
            password.Contains("placeholder", StringComparison.OrdinalIgnoreCase) ||
            password.Contains("change", StringComparison.OrdinalIgnoreCase);

    private static void ValidateAuth(IConfiguration configuration)
    {
        bool requireConfirmedEmail = configuration.GetValue<bool>("Auth:RequireConfirmedEmail");
        bool passwordResetEnabled = configuration.GetValue<bool>("Auth:PasswordResetEnabled");
        if (!requireConfirmedEmail && !passwordResetEnabled)
        {
            return;
        }

        if (passwordResetEnabled)
        {
            string? template = configuration["Auth:ResetPasswordUrlTemplate"];
            string[] allowedHosts =
                configuration.GetSection("Auth:AllowedResetPasswordHosts").Get<string[]>() ?? [];
            ValidateHttpsTemplate(template, allowedHosts, "Auth:ResetPasswordUrlTemplate");
        }

        if (requireConfirmedEmail)
        {
            string? template = configuration["Auth:ConfirmEmailUrlTemplate"];
            string[] allowedHosts =
                configuration.GetSection("Auth:AllowedConfirmEmailHosts").Get<string[]>() ?? [];
            ValidateHttpsTemplate(template, allowedHosts, "Auth:ConfirmEmailUrlTemplate");
        }
    }

    private static void ValidateHttpsTemplate(
        string? template,
        string[] allowedHosts,
        string settingName)
    {
        if (string.IsNullOrWhiteSpace(template) ||
            !template.Contains("{userId}", StringComparison.Ordinal) ||
            !template.Contains("{token}", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Production {settingName} must contain {{userId}} and {{token}} placeholders.");
        }

        string candidate = template
            .Replace("{userId}", "user", StringComparison.Ordinal)
            .Replace("{token}", "token", StringComparison.Ordinal);
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !allowedHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Production {settingName} must be an HTTPS URL on an allowed host.");
        }
    }
}
