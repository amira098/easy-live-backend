using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

public sealed class ProductionAuthConfigurationTests
{
    [Fact]
    public async Task ProductionWithoutEmailFeatures_StartsAndSupportsRegisterAndLogin()
    {
        using var factory = new ProductionAuthApiFactory(requireConfirmedEmail: false);
        using HttpClient client = factory.CreateProductionClient();
        string email = $"production-{Guid.NewGuid():N}@example.test";
        const string password = "Passw0rdOK";

        HttpResponseMessage registered = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, password, "Production test"));
        HttpResponseMessage loggedIn = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(email, password));

        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        Assert.Equal(HttpStatusCode.OK, loggedIn.StatusCode);
    }

    [Fact]
    public void ProductionWithEmailConfirmation_FailsStartupWithoutRealSender()
    {
        using var factory = new ProductionAuthApiFactory(requireConfirmedEmail: true);

        InvalidOperationException exception =
            Assert.Throws<InvalidOperationException>(() => factory.CreateProductionClient());

        Assert.Contains("Production requires a real IEmailSender", exception.Message);
    }

    private sealed class ProductionAuthApiFactory : WebApplicationFactory<Program>
    {
        private readonly SqliteConnection _connection = new($"DataSource=production-auth-{Guid.NewGuid():N};Mode=Memory;Cache=Shared");

        public ProductionAuthApiFactory(bool requireConfirmedEmail)
        {
            _connection.Open();
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(_connection)
                .Options;
            using var db = new AppDbContext(options);
            db.Database.EnsureCreated();
            RequireConfirmedEmail = requireConfirmedEmail;
        }

        private bool RequireConfirmedEmail { get; }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Production);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<AppDbContext>();
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddAppDbContext(options => options.UseSqlite(_connection.ConnectionString));
            });
        }

        public HttpClient CreateProductionClient()
        {
            var values = new Dictionary<string, string?>
            {
                ["Jwt__Key"] = "Q7!mR2#vX9@kL4$zT6&cP1*wN8+aB50H",
                ["ConnectionStrings__DefaultConnection"] =
                    "Server=tcp:sql.example.test,1433;Database=MoneyGrowth;User ID=test;Password=Test-Only-Database-Password-2026!;Encrypt=True;TrustServerCertificate=False",
                ["Seed__AdminEmail"] = "admin@example.test",
                ["Seed__AdminPassword"] = "Production-Test-Admin-Password-2026!",
                ["Auth__RequireConfirmedEmail"] = RequireConfirmedEmail.ToString(),
                ["Auth__PasswordResetEnabled"] = "false",
                ["Auth__ConfirmEmailUrlTemplate"] =
                    "https://example.test/confirm?userId={userId}&token={token}",
                ["Auth__AllowedConfirmEmailHosts__0"] = "example.test",
                ["RateLimiting__GlobalPermitLimit"] = "1000000",
                ["RateLimiting__AuthPermitLimit"] = "1000000"
            };
            Dictionary<string, string?> previousValues = values.Keys.ToDictionary(
                key => key,
                Environment.GetEnvironmentVariable);

            try
            {
                foreach ((string key, string? value) in values)
                {
                    Environment.SetEnvironmentVariable(key, value);
                }

                return CreateClient();
            }
            finally
            {
                foreach ((string key, string? value) in previousValues)
                {
                    Environment.SetEnvironmentVariable(key, value);
                }
            }
        }

        protected override IHost CreateHost(IHostBuilder builder)
        {
            IHost host = base.CreateHost(builder);
            using IServiceScope scope = host.Services.CreateScope();
            DbSeeder.SeedAsync(scope.ServiceProvider).GetAwaiter().GetResult();
            return host;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _connection.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
