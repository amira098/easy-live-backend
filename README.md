# MoneyGrowth backend

MoneyGrowth is the backend of a prepaid-card super-app. Customers buy cards that hold goods credit, service credit
and service units (for example 50 washes), then spend them at partner providers by showing a QR code to the cashier.
The API serves four audiences: the customer app, the cashier app, the provider portal and the admin dashboard.

It covers the provider catalog, card plans, wallet and ledger, QR redemptions, provider settlements and reversals,
reports, notifications and audit. Cards are activated by an administrator: there is no payment gateway yet, and email
and push delivery are not connected either. See the open items in
[FULL_IMPLEMENTATION_REPORT.md](docs/FULL_IMPLEMENTATION_REPORT.md).

## Architecture

One ASP.NET Core Minimal API project on .NET 10, with EF Core and SQL Server.

- **Vertical slices.** Each folder in `src/MoneyGrowth.Api/Features` holds the endpoints, contracts, validators and
  services of one feature: `Catalog`, `CardPlans`, `Cards`, `Redemptions`, `Settlements`, `Staff`, `AdminDashboard`,
  `Notifications`.
- **Auto-registered endpoints.** Every `IEndpoint` class is found by an assembly scan, and so is every FluentValidation
  validator. A new feature does not touch the endpoint mapping in `Program.cs`.
- **Secure by default.** Every route needs a JWT unless it calls `AllowAnonymous()`. The policies are `AdminOnly`,
  `ProviderOnly`, `CashierOnly` and `ProviderOrAdmin`.
- **Shared code.** `Auth` (Identity, JWT, refresh tokens), `Common` (errors, validation, paging, rate limits, background
  jobs), `Domain` (entities), `Persistence` (`AppDbContext`, configurations, migrations) and `Payments`.

## Run locally

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and a SQL Server instance. The commands
below are for PowerShell, from the repository root.

### 1. Configure user-secrets

`user-secrets set` replaces an existing value, so check what you already have first. This prints the values:

```powershell
dotnet user-secrets list --project src/MoneyGrowth.Api
```

Then set what is missing:

```powershell
# Random JWT signing key
$bytes = New-Object byte[] 64
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
dotnet user-secrets set "Jwt:Key" ([Convert]::ToBase64String($bytes)) --project src/MoneyGrowth.Api

# First administrator: at least 8 characters, with an uppercase letter, a lowercase letter and a digit
dotnet user-secrets set "Seed:AdminEmail" "<admin-email>" --project src/MoneyGrowth.Api
dotnet user-secrets set "Seed:AdminPassword" "<admin-password>" --project src/MoneyGrowth.Api

# Example for a local SQLEXPRESS instance; use your own server name
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost\SQLEXPRESS;Database=MoneyGrowth;Trusted_Connection=True;TrustServerCertificate=True" --project src/MoneyGrowth.Api
```

`TrustServerCertificate=True` is for local use only; Production refuses to start with it. All settings are in
[CONFIGURATION.md](docs/CONFIGURATION.md).

### 2. Apply the migrations

```powershell
dotnet run --project src/MoneyGrowth.Api --launch-profile http -- --migrate
```

This creates the database if needed, applies the migrations and exits. `--migrate` must be the first argument after
`--`. In Development, a normal start also applies pending migrations and creates the roles and the administrator.
Production does neither by default; deployments run `dotnet MoneyGrowth.Api.dll --migrate` as their own step, described
in [PHASE8B.md](docs/PHASE8B.md).

### 3. Start the API

```powershell
dotnet run --project src/MoneyGrowth.Api --launch-profile http
```

Swagger is at <http://localhost:5080/swagger>, in Development only. To call protected routes, copy the access token from
`POST /api/auth/login` into **Authorize**. [requests.http](requests.http) has ready-made authentication calls.

### Setup scripts

- `setup.ps1` (or `setup.cmd`) restores, builds and tests, then prints the steps above. It never reads or changes
  configuration. `-SkipTests` skips the tests.
- `setup.sh` does the same on Linux and macOS, and also creates `Jwt:Key` in user-secrets when it is missing.

### Docker Compose

`docker compose up --build` starts SQL Server and the API at <http://localhost:8080>. Set `MSSQL_SA_PASSWORD` and
`JWT_KEY` in your environment first. This setup is for local development only and does not create an administrator.

## Tests

```powershell
# Unit tests
dotnet test tests/MoneyGrowth.UnitTests

# Integration tests: the real API on in-memory SQLite. SQL Server tests show as skipped.
dotnet test tests/MoneyGrowth.IntegrationTests
```

SQLite does not reproduce SQL Server locking, migrations or query translation, so those have their own tests. They run
only when `RUN_SQLSERVER_TESTS` is `true`:

```powershell
$env:RUN_SQLSERVER_TESTS = "true"

# Existing instance. Leave this unset to start a Testcontainers instance instead, which needs Docker.
$env:SQLSERVER_TEST_CONNECTION = "Server=localhost\SQLEXPRESS;Trusted_Connection=True;TrustServerCertificate=True"

dotnet test tests/MoneyGrowth.IntegrationTests --filter "Category=SqlServer"
```

The login must be able to create databases. Each test creates its own `MoneyGrowth_Test_<id>` database and drops it
afterwards. [PHASE8A.md](docs/PHASE8A.md) has the details, including `LARGE_DATA_TEST_SCALE` for machines with little
memory.

## CI

[ci.yml](.github/workflows/ci.yml) runs on every push and pull request. In order, it:

1. restores and fails on any known NuGet vulnerability;
2. builds with warnings as errors;
3. runs the unit tests, then the integration tests on SQLite;
4. runs the SQL Server tests on Testcontainers, and fails if fewer than `MIN_SQLSERVER_TESTS` (currently 28) executed.
   Raise that number in `ci.yml` whenever you add a `[SqlServerFact]` test;
5. fails if the EF Core model has changes without a migration.

To check the last point locally:

```powershell
dotnet tool restore
dotnet ef migrations has-pending-model-changes --project src/MoneyGrowth.Api
```

## Before deploying

Production validates its settings at startup and needs a strong `Jwt__Key`, an encrypted SQL Server connection and
administrator credentials, all from a secret store. Behind a reverse proxy, set `ForwardedHeaders__KnownProxies__0`,
because the per-IP rate limits otherwise see the proxy as the client. Follow [CONFIGURATION.md](docs/CONFIGURATION.md)
and the runbook in [PHASE8B.md](docs/PHASE8B.md).

## Documentation

Some documents are in Arabic, marked (AR).

| Document | Contents |
|---|---|
| [API_SUMMARY.md](docs/API_SUMMARY.md) | All routes by audience, paging rules, query indexes |
| [openapi.json](docs/openapi.json) | OpenAPI document exported from the application |
| [FLUTTER_HANDOFF.md](docs/FLUTTER_HANDOFF.md) | Contract for the customer and cashier app teams (AR) |
| [CONFIGURATION.md](docs/CONFIGURATION.md) | Settings, environment variables, Docker Compose values |
| [ACCEPTANCE_TESTS.md](docs/ACCEPTANCE_TESTS.md) | The 15 acceptance groups and the assertions behind each |
| [FULL_IMPLEMENTATION_REPORT.md](docs/FULL_IMPLEMENTATION_REPORT.md) | Full state of the system: domain, rules, security, tests, open items (AR) |
| [STRUCTURE_REPORT.md](docs/STRUCTURE_REPORT.md) | Overview of the code structure (AR) |
| [package-decisions.md](docs/package-decisions.md) | Why each NuGet package is used or was rejected |

| Phase | Contents |
|---|---|
| [Phase 1](docs/PHASE1_API.md) | Categories, providers, branches, staff assignment |
| [Phase 2](docs/PHASE2_API.md) | Provider catalog items |
| [Phase 3](docs/PHASE3_API.md) | Card plan groups, plans, entitlements |
| [Phase 4](docs/PHASE4_API.md) | Card purchase, wallet, ledger |
| [Phase 5](docs/PHASE5_API.md) ([requests](docs/PHASE5_API.http)) | QR redemption, idempotency keys, locked QR codes |
| [Phase 6](docs/PHASE6_API.md) ([requests](docs/PHASE6_API.http)) | Provider portal, settlements, reversals |
| [Phase 7](docs/PHASE7_API.md) ([requests](docs/PHASE7_API.http)) | Admin dashboard, reports, users, audit |
| [Phase 8A](docs/PHASE8A.md) | SQL Server concurrency and tests, card expiry, account security |
| [Phase 8B](docs/PHASE8B.md) | Notifications, observability, deployment runbook |
| [Phase 8C](docs/PHASE8C_API.md) | Staff accounts |
