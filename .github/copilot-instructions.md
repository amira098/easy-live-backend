# Copilot Instructions for MoneyGrowth

## Project overview

MoneyGrowth is an ASP.NET Core 10 Web API and a reusable starter template.

- Main project: `src/MoneyGrowth.Api`
- Unit tests: `tests/MoneyGrowth.UnitTests`
- Integration tests: `tests/MoneyGrowth.IntegrationTests`
- Solution: `MoneyGrowth.slnx`
- SQL Server is used by the application.
- SQLite in-memory is used only by integration tests.
- `docs/STRUCTURE_REPORT.md` contains the project structure report.
- `README.md` and `docs/package-decisions.md` contain setup and architectural guidance.

When a requested change may affect architecture, configuration, authentication, persistence, or public API behavior, inspect the relevant existing implementation before editing.

## Technology and conventions

- Target framework: `.NET 10`
- Use C# 14/LangVersion latest-compatible syntax where appropriate.
- Use file-scoped namespaces.
- Use nullable reference types.
- Use implicit usings.
- Follow `.editorconfig` formatting.
- Use four spaces for C# files.
- Use two spaces for JSON, XML, project, props, and solution files.
- Prefer `var` for built-in types and apparent types.
- Do not add comments unless behavior or intent is not obvious.

## Project structure

Place code according to responsibility:

- `src/MoneyGrowth.Api/Auth/` - authentication, JWT, refresh tokens, and authorization.
- `src/MoneyGrowth.Api/Common/Endpoints/` - endpoint discovery and registration.
- `src/MoneyGrowth.Api/Common/Errors/` - application exceptions and RFC 7807 problem responses.
- `src/MoneyGrowth.Api/Common/Middleware/` - HTTP middleware.
- `src/MoneyGrowth.Api/Common/Pagination/` - pagination types and helpers.
- `src/MoneyGrowth.Api/Common/Security/` - CORS and rate limiting.
- `src/MoneyGrowth.Api/Common/Validation/` - FluentValidation endpoint filters.
- `src/MoneyGrowth.Api/Domain/` - domain entities and core models.
- `src/MoneyGrowth.Api/Persistence/` - EF Core context, migrations, configurations, seeding, and audit logic.
- `src/MoneyGrowth.Api/Features/` - new business features.
- `tests/MoneyGrowth.UnitTests/` - isolated unit tests.
- `tests/MoneyGrowth.IntegrationTests/` - full application and HTTP integration tests.

Keep dependencies flowing toward the infrastructure boundaries. Do not place HTTP or framework-specific concerns into domain entities unless there is an existing established pattern for it.

## API implementation

- Prefer ASP.NET Core Minimal APIs.
- Implement `IEndpoint` and place endpoint mapping classes in `Features/<FeatureName>/` or another appropriate existing feature folder.
- Use `IEndpointRouteBuilder.MapGroup(...)` for endpoint groups.
- Register all endpoints through the existing assembly scanning mechanism.
- Do not add normal feature endpoints directly to `Program.cs`.
- Chain `.AllowAnonymous()` for intentionally public endpoints.
- Keep endpoints protected by the secure-by-default fallback policy unless anonymous access is explicitly required.
- Use `AddAuth` policies for role or policy restrictions.
- Use `.WithValidation<T>()` on endpoints that accept a FluentValidation request.
- Document expected success and error responses with `.Produces...()` methods.
- Return consistent RFC 7807 problem responses through the existing exception handling infrastructure.
- Use `CancellationToken` for database and HTTP work.

## Validation and errors

- Represent request DTOs as immutable sealed records when a single request shape is appropriate.
- Create one `AbstractValidator<T>` per request type.
- Register validators through the existing assembly scan.
- Do not rely on DataAnnotations validation for request DTOs.
- Throw `AppException` or one of its existing specialized exceptions for expected application failures.
- Do not expose secrets, stack traces, SQL text, or internal implementation details in production error responses.
- Preserve `499` handling for canceled requests that belong to disconnected clients.

## Authentication and security

- The fallback authorization policy requires authentication.
- Health and authentication endpoints must explicitly opt out with `.AllowAnonymous()` when required.
- Never place JWT keys, database passwords, or admin credentials in source control or appsettings committed for production.
- Read secrets from user secrets, environment variables, Azure Key Vault, or the deployment secret provider.
- Continue to store only refresh-token SHA-256 hashes.
- Preserve refresh-token single-use rotation and theft-revocation behavior.
- Preserve account lockout behavior unless explicitly changing the authentication contract.
- Use secure, generic login failures to avoid unnecessary account disclosure.
- Do not disable HTTPS, HSTS, CORS restrictions, or rate limiting for convenience.
- When adding endpoints behind a reverse proxy, update forwarded-header configuration and IP-based rate limiting deliberately.

## EF Core and persistence

- Use `AppDbContext` for application persistence.
- Put entity mappings in `Persistence/Configurations/` using `IEntityTypeConfiguration<T>`.
- Derive application entities from `BaseEntity` only when audit fields and GUID v7 IDs are appropriate.
- Use `Guid.CreateVersion7()` for new application/entity IDs unless an external provider requires another identifier.
- Do not replace SQL Server behavior with EF Core InMemory.
- Use migrations for schema changes:
  `dotnet ef migrations add <Name> --project src/MoneyGrowth.Api --output-dir Persistence/Migrations`
- Add `DbSet<T>` properties to `AppDbContext` for feature entities.
- Use `AsNoTracking()` for read-only queries.
- Pass `CancellationToken` through EF Core operations.
- Use `TimeProvider` instead of direct `DateTime.UtcNow` in testable application code.
- Do not enable production startup migrations or seeding without explicit deployment requirements.
- Preserve SQL retry configuration and audit interceptor behavior.

## Configuration

- Bind configuration to typed options classes.
- Validate configuration data annotations and call `ValidateOnStart()` for startup-critical settings.
- Keep environment overrides and test overrides independent from eager configuration reads.
- Keep new settings in `appsettings.json` with safe defaults when appropriate.
- Document deployment settings in `README.md` or `docs/CONFIGURATION.md` when those documents exist.
- Never commit real secrets.

## Logging and observability

- Use Serilog structured logging.
- Preserve correlation IDs in request logs.
- Use named log contexts and structured placeholders.
- Log expected application failures at appropriate warning or information levels.
- Log unexpected exceptions at error level.
- Do not log passwords, refresh tokens, JWT keys, or complete sensitive request bodies.
- Avoid `CreateBootstrapLogger` unless it is intentionally compatible with multiple `WebApplicationFactory` hosts.

## Testing requirements

- Add focused unit tests for pure logic, validators, token behavior, paging, and time-dependent behavior.
- Add integration tests for endpoint contracts, authentication, authorization, validation, and database behavior.
- Use `WebApplicationFactory<Program>` for integration tests.
- Use the existing `ApiFactory` and `ApiCollection` patterns.
- Keep tests independent and deterministic.
- Inject `TimeProvider` for time-sensitive behavior.
- Do not mock EF Core when a real SQLite or SQL Server-backed test would verify the behavior more reliably.
- Remember that SQLite is not fully equivalent to SQL Server.
- Use SQL Server/Testcontainers coverage for SQL Server-specific behavior, migrations, concurrency, or raw SQL.

Before completing a change, run the smallest relevant test command:

```powershell
dotnet build MoneyGrowth.slnx
dotnet test MoneyGrowth.slnx --no-build
```

For a focused test project:

```powershell
dotnet test tests/MoneyGrowth.UnitTests/MoneyGrowth.UnitTests.csproj
dotnet test tests/MoneyGrowth.IntegrationTests/MoneyGrowth.IntegrationTests.csproj
```

Do not report success unless the build and relevant tests have actually passed.

## Package management

- Add package versions to `Directory.Packages.props`, not directly to individual project files.
- Keep `<PackageReference>` entries in project files without local versions.
- Prefer built-in ASP.NET Core features over new dependencies.
- Do not add a package without a clear need.
- Investigate NuGet vulnerability warnings after dependency changes.
- Run:

```powershell
dotnet list MoneyGrowth.slnx package --vulnerable --include-transitive
dotnet list MoneyGrowth.slnx package --outdated
```

## Code change workflow

1. Inspect relevant code and existing tests.
2. Make the smallest complete implementation.
3. Follow existing patterns before introducing a new abstraction.
4. Update directly related documentation.
5. Add or update focused tests.
6. Build and run relevant tests.
7. Review for security, cancellation, validation, and configuration edge cases.

Avoid unrelated refactors. Avoid silent fallback behavior, broad exception catches, speculative abstractions, and unnecessary casts.
