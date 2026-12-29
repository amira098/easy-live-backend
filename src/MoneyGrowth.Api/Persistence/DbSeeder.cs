using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence;

/// <summary>
/// Idempotent seeding: creates the Admin/User roles and, when <c>Seed:AdminEmail</c> and <c>Seed:AdminPassword</c>
/// are both configured (use user-secrets or environment variables, never source control), an administrator account.
/// </summary>
public static class DbSeeder
{
    public static async Task SeedAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var userManager = services.GetRequiredService<UserManager<AppUser>>();
        var db = services.GetRequiredService<AppDbContext>();
        var configuration = services.GetRequiredService<IConfiguration>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DbSeeder));
        string? adminEmail = configuration["Seed:AdminEmail"];
        string? adminPassword = configuration["Seed:AdminPassword"];

        (string? AdminErrors, bool AdminSeeded) result =
            await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
            {
                foreach (DashboardSection section in DashboardSectionDefaults.Create())
                {
                    if (!await db.DashboardSections.AnyAsync(
                        existing => existing.Key == section.Key,
                        cancellationToken))
                    {
                        db.DashboardSections.Add(section);
                    }
                }

                await db.SaveChangesAsync(cancellationToken);

                foreach (string role in new[] { Roles.Admin, Roles.User, Roles.Provider, Roles.Cashier })
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (await roleManager.RoleExistsAsync(role))
                    {
                        continue;
                    }

                    IdentityResult created = await roleManager.CreateAsync(
                        new IdentityRole<Guid>(role) { Id = Guid.CreateVersion7() });

                    if (!created.Succeeded)
                    {
                        throw new InvalidOperationException(
                            $"Could not create role '{role}': {string.Join("; ", created.Errors.Select(e => e.Description))}");
                    }
                }

                if (string.IsNullOrWhiteSpace(adminEmail) ||
                    string.IsNullOrWhiteSpace(adminPassword) ||
                    await userManager.FindByEmailAsync(adminEmail) is not null)
                {
                    return ((string?)null, false);
                }

                var admin = new AppUser
                {
                    UserName = adminEmail,
                    Email = adminEmail,
                    EmailConfirmed = true,
                    DisplayName = "Administrator"
                };

                IdentityResult createdAdmin = await userManager.CreateAsync(admin, adminPassword);
                if (!createdAdmin.Succeeded)
                {
                    return (string.Join("; ", createdAdmin.Errors.Select(e => e.Description)), false);
                }

                await userManager.AddToRolesAsync(admin, [Roles.Admin, Roles.User]);
                return ((string?)null, true);
            }, cancellationToken);

        if (result.AdminErrors is not null)
        {
            logger.LogError("Could not seed the admin user: {Errors}", result.AdminErrors);
        }
        else if (result.AdminSeeded)
        {
            logger.LogInformation("Seeded the configured admin account.");
        }
    }
}
