# Phase 8B: Notifications, observability, production operations, and CI

Phase 8B adds notification and device-token APIs, operational telemetry and health
checks, production configuration safeguards, migration commands, container assets,
CI checks, and this runbook. It does not add a push-provider integration or change
the routes from earlier phases.

## Notifications and devices

Authenticated user routes:

| Method | Route | Behavior |
|---|---|---|
| `GET` | `/api/notifications?page=&pageSize=&unreadOnly=` | Paged notifications for the caller only. |
| `POST` | `/api/notifications/{id}/read` | Mark one owned notification as read. |
| `POST` | `/api/notifications/read-all` | Mark all caller notifications as read. |
| `GET` | `/api/notifications/unread-count` | Return the caller's unread count. |
| `POST` | `/api/devices` | Register or refresh a device token. A unique token moves to the currently authenticated user in one transaction. |
| `DELETE` | `/api/devices/{token}` | Deactivate the caller's token binding; always returns `204`. |

Notifications are recorded in the same transaction as card activation/cancellation,
redemption completion/reversal, and settlement payment. A completed redemption message
includes the amount and provider name. Bodies and data exclude QR values and other
authentication secrets.

The expiry job sends at most one notification for each 7-day and 1-day threshold. It
skips missed 7-day thresholds outside the configured grace window, then allows a
1-day notice to be sent when that threshold becomes due. Unique card/threshold
records and transactional processing prevent duplicate threshold records across
instances. If both thresholds are due in one run, the job sends the 1-day notice
and records the 7-day threshold as skipped. Inactive, expired, no-expiry, and
empty-balance cards are ignored.
Read notifications are deleted after `Notifications:ReadRetentionDays` (90 days by
default).

`IPushSender` is an extension point only. The current implementation logs delivery
attempt metadata and does not contact FCM or another push provider. When a future
provider reports a token invalid, the delivery service deactivates it. Device tokens
are sensitive credentials and must not be logged.

## Observability and health

- OpenTelemetry instrumentation covers ASP.NET Core, `HttpClient`, and EF Core.
- OTLP export is disabled by default and is enabled only when configured; see
  [configuration](./CONFIGURATION.md).
- Custom metrics cover completed/failed redemptions (by reason), concurrency
  conflicts, QR token creation/locking, card activation, and background-job duration.
- Correlation IDs are returned in `X-Correlation-Id` and included in Problem Details.
- Request logging redacts device-token route values. Tokens, passwords, QR values,
  and plain-text emails must not be logged.
- `GET /health/live` checks only process liveness. `GET /health/ready` checks the
  database. Both are anonymous and expose only a generic status.
- Swagger is available only in Development. HSTS is enabled outside Development and
  Testing. Configure explicit CORS origins and trusted forwarded-header proxies.

## Production and migrations

Production requires a strong `Jwt__Key`, a remote encrypted SQL Server connection
with certificate validation, and bootstrap admin credentials. Production defaults
`Database__MigrateOnStartup` and `Database__SeedOnStartup` to `false`; migrations
must be a deployment step, not an action performed independently by every API
instance.

Run the migration command once with the same production environment and secret
provider as the application:

```powershell
dotnet MoneyGrowth.Api.dll --migrate
```

The first argument must be exactly `--migrate` (case-sensitive). The command
applies migrations and exits without starting the web server.

Generate an idempotent SQL script for controlled DBA review/application:

```powershell
New-Item -ItemType Directory -Force .\artifacts | Out-Null
dotnet MoneyGrowth.Api.dll --generate-idempotent-script .\artifacts\MoneyGrowth.Migrations.sql
```

The first argument must be exactly `--generate-idempotent-script` (case-sensitive),
and the second argument is the required output path. A missing path is an error.

Run the migration check during development and CI:

```powershell
dotnet tool restore
dotnet ef migrations has-pending-model-changes --project src/MoneyGrowth.Api
```

Recommended deployment order:

1. Back up the database and verify that the backup is restorable.
2. Deploy the application image and its secret/configuration references.
3. Run exactly one migration command, or apply the reviewed idempotent SQL script.
4. Start/scale API instances with both startup migration and seeding disabled.
5. Confirm `/health/ready`, check telemetry/logging, and monitor job/HTTP errors.

Use SQL Server's supported full/differential/log backup schedule for the required
recovery-point objective. Store backups outside the application host, protect them
like production data, and regularly perform a restore test in an isolated environment.

## Docker and CI

`Dockerfile` builds and publishes the API in multiple stages and runs the final image
as the non-root ASP.NET container user. `docker-compose.yml` is a local SQL Server
example only; its certificate-trust and startup-migration settings are not suitable
for production.

GitHub Actions restores and builds with warnings as errors, runs unit and integration
tests, runs the SQL Server Testcontainers migration test, checks NuGet advisories,
and fails when EF detects model changes without a migration.

## API versioning decision

API versioning is deferred. Adding a versioned prefix would change all current
routes, while implicit versioning would not provide a useful compatibility contract.
Existing routes remain unchanged; introduce an explicit versioning strategy in a
separate breaking-change decision.

## Known limitations and open items

- Push delivery is a no-op/logging extension point; FCM/APNs credentials and delivery
  receipts are not integrated.
- SQL Server-backed CI currently verifies migrations and the expiry uniqueness index;
  broader production-provider concurrency coverage remains future work.
- The application has no versioned `/api/v1` route surface.
- Operational dashboards/alerts for the exported metrics and OTLP collector are
  deployment responsibilities.
- SQL Server backup retention, encryption-at-rest, and recovery-point objectives
  must be selected and tested by each deployment.
