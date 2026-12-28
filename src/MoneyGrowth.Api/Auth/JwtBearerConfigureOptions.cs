using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Auth;

/// <summary>
/// Configures <see cref="JwtBearerOptions"/> lazily from <see cref="JwtOptions"/> (instead of reading configuration
/// eagerly in Program.cs) so that configuration overrides, e.g. in tests, are honoured.
/// </summary>
public sealed class JwtBearerConfigureOptions(IOptions<JwtOptions> jwtOptions) : IConfigureNamedOptions<JwtBearerOptions>
{
    public void Configure(string? name, JwtBearerOptions options)
    {
        if (name != JwtBearerDefaults.AuthenticationScheme)
        {
            return;
        }

        JwtOptions jwt = jwtOptions.Value;

        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = "sub",
            RoleClaimType = "role"
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                string? subject = context.Principal?.FindFirst("sub")?.Value;
                if (!Guid.TryParse(subject, out Guid userId))
                {
                    context.Fail("The access token subject is invalid.");
                    return;
                }

                IServiceProvider services = context.HttpContext.RequestServices;
                AppDbContext db = services.GetRequiredService<AppDbContext>();
                AppUser? user = await db.Users
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        candidate => candidate.Id == userId,
                        context.HttpContext.RequestAborted);
                DateTimeOffset now = services.GetRequiredService<TimeProvider>().GetUtcNow();
                if (user is null ||
                    !user.IsActive ||
                    (user.LockoutEnabled && user.LockoutEnd > now))
                {
                    context.Fail("The user account is not active.");
                    return;
                }

                context.HttpContext.Items[PasswordChangeRequiredMiddleware.UserStateKey] =
                    user.MustChangePassword;

                UserManager<AppUser> userManager = services.GetRequiredService<UserManager<AppUser>>();
                string[] currentRoles = (await userManager.GetRolesAsync(user))
                    .Order(StringComparer.Ordinal)
                    .ToArray();
                string[] tokenRoles = context.Principal!
                    .FindAll("role")
                    .Select(claim => claim.Value)
                    .Order(StringComparer.Ordinal)
                    .ToArray();
                if (!currentRoles.SequenceEqual(tokenRoles, StringComparer.Ordinal))
                {
                    context.Fail("The user's roles have changed.");
                }
            }
        };
    }

    public void Configure(JwtBearerOptions options) => Configure(Options.DefaultName, options);
}
