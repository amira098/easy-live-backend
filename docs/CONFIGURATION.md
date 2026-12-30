# Configuration and environment variables

ASP.NET Core configuration uses double underscores for environment-variable nesting.
For example, `Jwt__Key` overrides `Jwt:Key`. Keep production values in the deployment
secret provider; do not commit `.env` files, production appsettings files, or credentials.

## Required values

| Environment variable | Purpose |
|---|---|
| `ConnectionStrings__DefaultConnection` | SQL Server connection string. Production requires a remote server, encrypted transport, and certificate validation (`Encrypt=True;TrustServerCertificate=False`). |
| `Jwt__Key` | JWT signing secret. Production requires at least 32 characters and rejects weak/repeated or placeholder values. |
| `Seed__AdminEmail` | Production bootstrap administrator email; required at startup even when database seeding is disabled. |
| `Seed__AdminPassword` | Strong production bootstrap administrator password (at least 16 characters, upper/lowercase, digit, and symbol); required at startup even when seeding is disabled. |

Set `ASPNETCORE_ENVIRONMENT=Production` for production deployments. Do not copy
Development or integration-test secrets into production.

## Optional application settings

| Environment variable | Default / behavior |
|---|---|
| `Jwt__Issuer`, `Jwt__Audience` | `MoneyGrowth`, `MoneyGrowth.Clients` |
| `Jwt__AccessTokenMinutes`, `Jwt__RefreshTokenDays` | 15 minutes, 7 days |
| `Cors__AllowedOrigins__0` | Add one indexed value per explicitly allowed browser origin. Empty by default. |
| `ForwardedHeaders__KnownProxies__0` | Add one trusted proxy IP per indexed value. Forwarded headers are not trusted from arbitrary proxies. |
| `RateLimiting__GlobalPermitLimit`, `RateLimiting__GlobalWindowSeconds` | 100 requests per 60 seconds by default. |
| `RateLimiting__AuthPermitLimit`, `RateLimiting__AuthWindowSeconds` | 10 requests per 60 seconds by default. |
| `RateLimiting__AccountSecurityPermitLimit`, `RateLimiting__AccountSecurityWindowSeconds` | 5 requests per 60 seconds per normalized account/email key by default. |
| `RateLimiting__CashierPermitLimit`, `RateLimiting__CashierWindowSeconds` | 30 requests per 60 seconds per authenticated user by default. |
| `RateLimiting__ReportViewPermitLimit`, `RateLimiting__ReportViewWindowSeconds` | 60 requests per 60 seconds per admin by default, shared by the admin dashboard, JSON reports, and the audit log. |
| `RateLimiting__ReportExportPermitLimit`, `RateLimiting__ReportExportWindowSeconds` | 10 CSV exports per 60 seconds per admin by default, counted separately from JSON views. |
| `RateLimiting__AdminStaffAccountPermitLimit`, `RateLimiting__AdminStaffAccountWindowSeconds` | 60 staff accounts created per 3600 seconds per admin by default. Rejected requests count too. |
| `RateLimiting__ProviderStaffAccountPermitLimit`, `RateLimiting__ProviderStaffAccountWindowSeconds` | 20 staff accounts created per 3600 seconds per provider by default. Rejected requests count too. |
| `Reports__CsvMaxRows` | 100,000 rows. |
| `Database__MigrateOnStartup` | `false` in Production. Enable only for local development or an explicitly single-instance deployment. |
| `Database__SeedOnStartup` | `false` in Production. |
| `Notifications__ExpiryGraceHours` | 12-hour threshold grace window. |
| `Notifications__ReadRetentionDays` | 90 days. |
| `Notifications__ExpiryBatchSize` | 100 cards per job run. |
| `Notifications__JobIntervalMinutes` | 60 minutes. |
| `Telemetry__Enabled` | `false`. OTLP export is opt-in in every environment. |
| `Telemetry__OtlpEndpoint` | OTLP collector endpoint. Required with `Telemetry__Enabled=true`; invalid endpoints fail startup. Production requires HTTPS unless explicitly allowed. |
| `Telemetry__OtlpHeaders` | Optional OTLP exporter headers. Treat as secret. |
| `Telemetry__AllowInsecure` | `false`; explicitly permits a non-HTTPS OTLP endpoint outside the production default. |

## Local development

`docker-compose.yml` runs SQL Server and the API. Supply values in the shell or a
local, ignored `.env` file:

```text
MSSQL_SA_PASSWORD=<strong-local-password>
JWT_KEY=<random-local-signing-secret-at-least-32-characters>
CORS_ALLOWED_ORIGIN=http://localhost:3000
```

The compose profile is for local development, enables startup migrations, disables
seeding, and trusts the local SQL Server certificate. Do not use these settings as a
production template.

The checked-in migrations create the current schema from an empty database. For
disposable local databases created by an earlier schema, recreate the database
before applying the edited migration history; the production startup-migration
default remains disabled.

For production, mount secrets through the platform's secret mechanism and set the
variables above. Restrict CORS origins, configure only actual trusted proxy addresses,
and keep OTLP disabled unless a collector is configured.
