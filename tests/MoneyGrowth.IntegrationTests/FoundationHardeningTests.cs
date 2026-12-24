using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.BackgroundJobs;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class FoundationHardeningTests(ApiFactory factory)
{
    [Fact]
    public async Task RolesAndPolicies_AreRegistered()
    {
        using IServiceScope scope = factory.Services.CreateScope();

        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();

        Assert.True(await roleManager.RoleExistsAsync(Roles.Admin));
        Assert.True(await roleManager.RoleExistsAsync(Roles.User));
        Assert.True(await roleManager.RoleExistsAsync(Roles.Provider));
        Assert.True(await roleManager.RoleExistsAsync(Roles.Cashier));

        var policyProvider = scope.ServiceProvider.GetRequiredService<IAuthorizationPolicyProvider>();

        Assert.True(await policyProvider.GetPolicyAsync(Policies.AdminOnly) is not null);
        Assert.True(await policyProvider.GetPolicyAsync(Policies.ProviderOnly) is not null);
        Assert.True(await policyProvider.GetPolicyAsync(Policies.CashierOnly) is not null);
        Assert.True(await policyProvider.GetPolicyAsync(Policies.ProviderOrAdmin) is not null);
    }

    [Fact]
    public async Task RefreshTokenCleanup_RemovesOnlyOldExpiredOrRevokedTokens()
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        TimeProvider timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        var user = new AppUser
        {
            Email = $"cleanup-{Guid.NewGuid():N}@example.com",
            UserName = $"cleanup-{Guid.NewGuid():N}@example.com"
        };

        db.Users.Add(user);
        await db.SaveChangesAsync();

        DateTimeOffset now = timeProvider.GetUtcNow();

        var oldExpired = new RefreshToken
        {
            UserId = user.Id,
            TokenHash = Guid.NewGuid().ToString("N"),
            ExpiresAt = now.AddDays(-31)
        };

        var oldRevoked = new RefreshToken
        {
            UserId = user.Id,
            TokenHash = Guid.NewGuid().ToString("N"),
            ExpiresAt = now.AddDays(7),
            RevokedAt = now.AddDays(-31)
        };

        var recentRevoked = new RefreshToken
        {
            UserId = user.Id,
            TokenHash = Guid.NewGuid().ToString("N"),
            ExpiresAt = now.AddDays(7),
            RevokedAt = now.AddDays(-2)
        };

        var active = new RefreshToken
        {
            UserId = user.Id,
            TokenHash = Guid.NewGuid().ToString("N"),
            ExpiresAt = now.AddDays(7)
        };

        db.RefreshTokens.AddRange(oldExpired, oldRevoked, recentRevoked, active);
        await db.SaveChangesAsync();

        var cleanup = scope.ServiceProvider
            .GetServices<IHostedService>()
            .OfType<ExpiredRefreshTokenCleanupService>()
            .Single();

        int deleted = await cleanup.CleanupAsync();

        Assert.Equal(2, deleted);
        Assert.False(await db.RefreshTokens.AnyAsync(token => token.Id == oldExpired.Id));
        Assert.False(await db.RefreshTokens.AnyAsync(token => token.Id == oldRevoked.Id));
        Assert.True(await db.RefreshTokens.AnyAsync(token => token.Id == recentRevoked.Id));
        Assert.True(await db.RefreshTokens.AnyAsync(token => token.Id == active.Id));
    }
}
