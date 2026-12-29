using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Auth;

public static class AuthExtensions
{
    /// <summary>
    /// Registers Identity (users/roles), JWT bearer authentication and a secure-by-default authorization setup:
    /// every endpoint requires an authenticated user unless it opts out with <c>.AllowAnonymous()</c>.
    /// </summary>
    public static IServiceCollection AddAuth(this IServiceCollection services)
    {
        services.AddOptions<JwtOptions>()
            .BindConfiguration(JwtOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<AuthSettings>()
            .BindConfiguration(AuthSettings.SectionName)
            .ValidateOnStart();

        services.AddHttpContextAccessor();

        services.AddIdentityCore<AppUser>(options =>
            {
                options.Password.RequiredLength = 8;
                options.Password.RequireDigit = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireNonAlphanumeric = false;

                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);

                options.User.RequireUniqueEmail = true;
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddTokenProvider<EmailConfirmationTokenProvider>("EmailConfirmation")
            .AddTokenProvider<PasswordResetTokenProvider>("PasswordReset");

        services.AddOptions<EmailConfirmationTokenProviderOptions>();
        services.AddOptions<PasswordResetTokenProviderOptions>();

        services.Configure<IdentityOptions>(options =>
        {
            options.Tokens.EmailConfirmationTokenProvider = "EmailConfirmation";
            options.Tokens.PasswordResetTokenProvider = "PasswordReset";
        });

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer();
        services.ConfigureOptions<JwtBearerConfigureOptions>();

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(Policies.AdminOnly, policy => policy.RequireRole(Roles.Admin))
            .AddPolicy(Policies.ProviderOnly, policy => policy.RequireRole(Roles.Provider))
            .AddPolicy(Policies.CashierOnly, policy => policy.RequireRole(Roles.Cashier))
            .AddPolicy(Policies.ProviderOrAdmin, policy => policy.RequireRole(Roles.Provider, Roles.Admin));

        services.AddSingleton<ITokenService, TokenService>();
        services.AddSingleton<IAccountSecurityRateLimiter, AccountSecurityRateLimiter>();
        services.AddSingleton<IAuthDelay, AuthDelay>();
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddScoped<AuthService>();

        return services;
    }
}
