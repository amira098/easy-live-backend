using Microsoft.Data.SqlClient;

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
}
