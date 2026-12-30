using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Auth;

internal static class AccountAccessExtensions
{
    /// <summary>
    /// Replaces the password with a generated temporary one and marks the tracked user as having to change it.
    /// The caller saves the flag, revokes refresh tokens and returns the password exactly once.
    /// </summary>
    public static async Task<string> AssignTemporaryPasswordAsync(
        this UserManager<AppUser> userManager,
        AppUser user)
    {
        string temporaryPassword = TemporaryPasswordGenerator.Generate();
        string resetToken = await userManager.GeneratePasswordResetTokenAsync(user);
        IdentityResult reset = await userManager.ResetPasswordAsync(user, resetToken, temporaryPassword);
        if (!reset.Succeeded)
        {
            throw new AppException(
                StatusCodes.Status400BadRequest,
                "Password reset failed",
                "The temporary password could not be assigned.");
        }

        user.MustChangePassword = true;
        return temporaryPassword;
    }

    public static Task<int> RevokeRefreshTokensAsync(
        this AppDbContext db,
        Guid userId,
        DateTimeOffset now,
        CancellationToken ct)
        => db.RefreshTokens
            .Where(token => token.UserId == userId && token.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(token => token.RevokedAt, (DateTimeOffset?)now),
                ct);
}
