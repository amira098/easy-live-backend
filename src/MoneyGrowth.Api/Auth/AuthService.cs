using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MoneyGrowth.Api.Common.DatabaseCommands;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Auth;

public sealed class AuthService(
    UserManager<AppUser> userManager,
    AppDbContext db,
    ITokenService tokens,
    IOptions<JwtOptions> jwtOptions,
    IOptions<AuthSettings> authSettings,
    IEmailSender emailSender,
    IAccountSecurityRateLimiter accountSecurityRateLimiter,
    IAuthDelay authDelay,
    TimeProvider timeProvider,
    ILogger<AuthService> logger)
{
    public async Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken)
    {
        if (await userManager.FindByEmailAsync(request.Email) is not null)
        {
            // Note: this reveals that an email is registered (account enumeration). See docs/package-decisions.md.
            throw new ConflictException("An account with this email already exists.");
        }

        var user = new AppUser
        {
            UserName = request.Email,
            Email = request.Email,
            EmailConfirmed = false,
            DisplayName = request.DisplayName
        };

        IdentityResult created = await userManager.CreateAsync(user, request.Password);
        if (!created.Succeeded)
        {
            throw new AppException(
                StatusCodes.Status400BadRequest,
                "Registration failed",
                string.Join(" ", created.Errors.Select(error => error.Description)));
        }

        // The "User" role must exist: enable Database:SeedOnStartup once, or run DbSeeder (see README).
        await userManager.AddToRoleAsync(user, Roles.User);

        if (authSettings.Value.RequireConfirmedEmail)
        {
            await SendConfirmationEmailAsync(user, cancellationToken);
        }

        return await IssueTokensAsync(user, cancellationToken);
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        // Same generic failure for unknown user, wrong password and lockout.
        AppUser? user = await userManager.FindByEmailAsync(request.Email);
        if (user is null)
        {
            throw InvalidCredentials();
        }

        if (!user.IsActive || await userManager.IsLockedOutAsync(user))
        {
            throw InvalidCredentials();
        }

        if (!await userManager.CheckPasswordAsync(user, request.Password))
        {
            await userManager.AccessFailedAsync(user);
            throw InvalidCredentials();
        }

        await userManager.ResetAccessFailedCountAsync(user);
        if (authSettings.Value.RequireConfirmedEmail && !user.EmailConfirmed)
        {
            throw new AppException(
                StatusCodes.Status403Forbidden,
                "Forbidden",
                "Email confirmation is required before login.",
                "EmailNotConfirmed");
        }

        return await IssueTokensAsync(user, cancellationToken);
    }

    public async Task<AuthResponse> RefreshAsync(RefreshRequest request, CancellationToken cancellationToken)
    {
        string hash = tokens.HashToken(request.RefreshToken);
        DateTimeOffset now = timeProvider.GetUtcNow();

        RefreshToken? stored = await db.RefreshTokens
            .AsNoTracking()
            .FirstOrDefaultAsync(token => token.TokenHash == hash, cancellationToken);

        if (stored is null)
        {
            throw InvalidRefreshToken();
        }

        if (stored.RevokedAt is not null)
        {
            // A revoked token was presented again: assume theft and revoke every active token of this user.
            await RevokeAllForUserAsync(stored.UserId, now, cancellationToken);
            throw InvalidRefreshToken();
        }

        if (!stored.IsActive(now))
        {
            throw InvalidRefreshToken();
        }

        AppUser? user = await userManager.FindByIdAsync(stored.UserId.ToString());
        if (user is null || !user.IsActive || await userManager.IsLockedOutAsync(user))
        {
            await RevokeAllForUserAsync(stored.UserId, now, cancellationToken);
            throw InvalidRefreshToken();
        }

        // Single-use rotation: the conditional update succeeds for exactly one concurrent caller.
        string newRefreshToken = tokens.GenerateRefreshToken();
        string newHash = tokens.HashToken(newRefreshToken);

        int claimed = await db.RefreshTokens
            .Where(token => token.Id == stored.Id && token.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(token => token.RevokedAt, (DateTimeOffset?)now)
                    .SetProperty(token => token.ReplacedByTokenHash, newHash),
                cancellationToken);

        if (claimed == 0)
        {
            await RevokeAllForUserAsync(stored.UserId, now, cancellationToken);
            throw InvalidRefreshToken();
        }

        IList<string> roles = await userManager.GetRolesAsync(user);
        AccessToken access = tokens.CreateAccessToken(user, roles);
        DateTimeOffset refreshExpires = await StoreRefreshTokenAsync(user.Id, newHash, now, cancellationToken);

        return new AuthResponse(access.Token, access.ExpiresAt, newRefreshToken, refreshExpires);
    }

    public async Task LogoutAsync(LogoutRequest request, CancellationToken cancellationToken)
    {
        string hash = tokens.HashToken(request.RefreshToken);
        DateTimeOffset now = timeProvider.GetUtcNow();

        // Idempotent: unknown or already revoked tokens are silently ignored.
        await db.RefreshTokens
            .Where(token => token.TokenHash == hash && token.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(token => token.RevokedAt, (DateTimeOffset?)now),
                cancellationToken);
    }

    public async Task<AuthResponse> ChangePasswordAsync(
        Guid userId,
        ChangePasswordRequest request,
        CancellationToken cancellationToken)
    {
        if (!accountSecurityRateLimiter.TryAcquire($"user:{userId:D}"))
        {
            throw RateLimitExceeded();
        }

        if (string.Equals(request.CurrentPassword, request.NewPassword, StringComparison.Ordinal))
        {
            throw new AppException(
                StatusCodes.Status400BadRequest,
                "Invalid password",
                "The new password must be different from the current password.");
        }

        AppUser? authenticatedUser = await userManager.FindByIdAsync(userId.ToString());
        if (authenticatedUser is null)
        {
            throw new AppException(
                StatusCodes.Status401Unauthorized,
                "Unauthorized",
                "The authenticated user was not found.");
        }

        if (!await userManager.CheckPasswordAsync(authenticatedUser, request.CurrentPassword))
        {
            await userManager.AccessFailedAsync(authenticatedUser);
            throw new AppException(
                StatusCodes.Status400BadRequest,
                "Invalid password",
                "The current password is incorrect.");
        }

        try
        {
            (AuthResponse? Response, AppException? Error) outcome =
                await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
                {
                    AppUser? user = await userManager.FindByIdAsync(userId.ToString());
                    if (user is null)
                    {
                        throw new AppException(
                            StatusCodes.Status401Unauthorized,
                            "Unauthorized",
                            "The authenticated user was not found.");
                    }

                    if (!await userManager.CheckPasswordAsync(user, request.CurrentPassword))
                    {
                        await userManager.AccessFailedAsync(user);
                        return ((AuthResponse?)null, new AppException(
                            StatusCodes.Status400BadRequest,
                            "Invalid password",
                            "The current password is incorrect."));
                    }

                    IdentityResult changed = await userManager.ChangePasswordAsync(
                        user,
                        request.CurrentPassword,
                        request.NewPassword);
                    if (!changed.Succeeded)
                    {
                        if (changed.Errors.Any(error => error.Code == "PasswordMismatch"))
                        {
                            await userManager.AccessFailedAsync(user);
                            return ((AuthResponse?)null, InvalidPassword(changed));
                        }

                        throw InvalidPassword(changed);
                    }

                    user.MustChangePassword = false;
                    await db.SaveChangesAsync(cancellationToken);
                    await RevokeAllForUserAsync(user.Id, timeProvider.GetUtcNow(), cancellationToken);
                    AuthResponse response = await IssueTokensAsync(user, cancellationToken);
                    return (response, (AppException?)null);
                }, cancellationToken);

            if (outcome.Error is not null)
            {
                throw outcome.Error;
            }

            return outcome.Response
                ?? throw new InvalidOperationException("Password change completed without an authentication response.");
        }
        catch (Exception exception) when (
            DatabaseExceptionClassifier.IsTransientOrConflict(exception))
        {
            throw DatabaseConflictMapper.Map(
                exception,
                "password_change",
                "The password change conflicted with another update.");
        }
    }

    public async Task ConfirmEmailAsync(
        Guid userId,
        string token,
        CancellationToken cancellationToken)
    {
        try
        {
            await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
            {
                AppUser? user = await db.Users.FirstOrDefaultAsync(
                    candidate => candidate.Id == userId,
                    cancellationToken);
                if (user is null || user.EmailConfirmed)
                {
                    throw new AppException(
                        StatusCodes.Status400BadRequest,
                        "Email confirmation failed",
                        "The confirmation link is invalid or has expired.");
                }

                IdentityResult confirmed = await userManager.ConfirmEmailAsync(user, token);
                if (!confirmed.Succeeded)
                {
                    throw new AppException(
                        StatusCodes.Status400BadRequest,
                        "Email confirmation failed",
                        "The confirmation link is invalid or has expired.");
                }
            }, cancellationToken);
        }
        catch (Exception exception) when (
            DatabaseExceptionClassifier.IsTransientOrConflict(exception))
        {
            throw DatabaseConflictMapper.Map(
                exception,
                "email_confirmation",
                "Email confirmation conflicted with another update.");
        }
    }

    public async Task ResendConfirmationAsync(
        string email,
        CancellationToken cancellationToken)
    {
        string normalizedEmail = email.Trim().ToLowerInvariant();
        if (!accountSecurityRateLimiter.TryAcquire($"email:{normalizedEmail}"))
        {
            throw RateLimitExceeded();
        }

        AppUser? user = await userManager.FindByEmailAsync(email);
        if (authSettings.Value.RequireConfirmedEmail &&
            user is not null &&
            user.IsActive &&
            !user.EmailConfirmed)
        {
            await SendConfirmationEmailSafelyAsync(user, cancellationToken);
        }
    }

    public async Task ForgotPasswordAsync(
        string email,
        CancellationToken cancellationToken)
    {
        string normalizedEmail = email.Trim().ToLowerInvariant();
        if (!accountSecurityRateLimiter.TryAcquire($"email:{normalizedEmail}"))
        {
            throw RateLimitExceeded();
        }

        long startTimestamp = timeProvider.GetTimestamp();
        AppUser? user = await userManager.FindByEmailAsync(email);
        if (authSettings.Value.PasswordResetEnabled && user is { IsActive: true })
        {
            await SendPasswordResetEmailSafelyAsync(user, cancellationToken);
        }

        TimeSpan remaining = TimeSpan.FromSeconds(1) - timeProvider.GetElapsedTime(startTimestamp);
        if (remaining > TimeSpan.Zero)
        {
            await authDelay.DelayAsync(remaining, cancellationToken);
        }
    }

    public async Task ResetPasswordAsync(
        ResetPasswordRequest request,
        CancellationToken cancellationToken)
    {
        if (!authSettings.Value.PasswordResetEnabled)
        {
            throw InvalidReset();
        }

        try
        {
            await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
            {
                AppUser? user = await userManager.FindByEmailAsync(request.Email);
                if (user is null)
                {
                    throw InvalidReset();
                }

                IdentityResult reset = await userManager.ResetPasswordAsync(
                    user,
                    request.Token,
                    request.NewPassword);
                if (!reset.Succeeded)
                {
                    throw InvalidReset();
                }

                user.MustChangePassword = false;
                await db.SaveChangesAsync(cancellationToken);
                await RevokeAllForUserAsync(user.Id, timeProvider.GetUtcNow(), cancellationToken);
            }, cancellationToken);
        }
        catch (Exception exception) when (
            DatabaseExceptionClassifier.IsTransientOrConflict(exception))
        {
            throw DatabaseConflictMapper.Map(
                exception,
                "password_reset",
                "Password reset conflicted with another update.");
        }
    }

    public async Task<UserResponse?> GetUserAsync(Guid userId)
    {
        AppUser? user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return null;
        }

        IList<string> roles = await userManager.GetRolesAsync(user);
        return new UserResponse(
            user.Id,
            user.Email ?? string.Empty,
            user.DisplayName,
            roles.ToList(),
            user.MustChangePassword);
    }

    private async Task<AuthResponse> IssueTokensAsync(AppUser user, CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        IList<string> roles = await userManager.GetRolesAsync(user);
        AccessToken access = tokens.CreateAccessToken(user, roles);

        string refreshToken = tokens.GenerateRefreshToken();
        DateTimeOffset refreshExpires = await StoreRefreshTokenAsync(
            user.Id, tokens.HashToken(refreshToken), now, cancellationToken);

        return new AuthResponse(access.Token, access.ExpiresAt, refreshToken, refreshExpires);
    }

    private async Task<DateTimeOffset> StoreRefreshTokenAsync(
        Guid userId,
        string tokenHash,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        DateTimeOffset expiresAt = now.AddDays(jwtOptions.Value.RefreshTokenDays);

        db.RefreshTokens.Add(new RefreshToken
        {
            UserId = userId,
            TokenHash = tokenHash,
            ExpiresAt = expiresAt
        });

        await db.SaveChangesAsync(cancellationToken);
        return expiresAt;
    }

    private Task<int> RevokeAllForUserAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
        => db.RefreshTokens
            .Where(token => token.UserId == userId && token.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(token => token.RevokedAt, (DateTimeOffset?)now),
                cancellationToken);

    private async Task SendConfirmationEmailAsync(
        AppUser user,
        CancellationToken cancellationToken)
    {
        string token = await userManager.GenerateEmailConfirmationTokenAsync(user);
        string url = authSettings.Value.BuildConfirmEmailUrl(user.Id, token);
        await emailSender.SendAsync(
            new EmailMessage(
                user.Email ?? string.Empty,
                "Confirm your MoneyGrowth account",
                $"<p>Confirm your account: <a href=\"{url}\">Confirm email</a></p>",
                $"Confirm your account: {url}"),
            cancellationToken);
    }

    private async Task SendConfirmationEmailSafelyAsync(
        AppUser user,
        CancellationToken cancellationToken)
    {
        try
        {
            await SendConfirmationEmailAsync(user, cancellationToken);
        }
        catch (EmailSenderException exception)
        {
            logger.LogWarning(exception, "Could not send email confirmation.");
        }
    }

    private async Task SendPasswordResetEmailSafelyAsync(
        AppUser user,
        CancellationToken cancellationToken)
    {
        try
        {
            string token = await userManager.GeneratePasswordResetTokenAsync(user);
            string url = authSettings.Value.BuildResetPasswordUrl(user.Id, token);
            await emailSender.SendAsync(
                new EmailMessage(
                    user.Email ?? string.Empty,
                    "Reset your MoneyGrowth password",
                    $"<p>Reset your password: <a href=\"{url}\">Reset password</a></p>",
                    $"Reset your password: {url}"),
                cancellationToken);
        }
        catch (EmailSenderException exception)
        {
            logger.LogWarning(exception, "Could not send password reset email.");
        }
    }

    private static AppException InvalidPassword(IdentityResult result)
        => new(
            StatusCodes.Status400BadRequest,
            "Invalid password",
            string.Join(" ", result.Errors.Select(error => error.Description)));

    private static AppException InvalidReset()
        => new(
            StatusCodes.Status400BadRequest,
            "Password reset failed",
            "The reset link is invalid or has expired.");

    private static AppException RateLimitExceeded()
        => new(
            StatusCodes.Status429TooManyRequests,
            "Too many requests",
            "Rate limit exceeded. Try again later.",
            "RateLimitExceeded");

    private static AppException InvalidCredentials()
        => new(StatusCodes.Status401Unauthorized, "Unauthorized", "Invalid email or password.");

    private static AppException InvalidRefreshToken()
        => new(StatusCodes.Status401Unauthorized, "Unauthorized", "The refresh token is invalid or has expired.");
}
