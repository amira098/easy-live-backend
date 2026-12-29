using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Security;
using MoneyGrowth.Api.Common.Validation;

namespace MoneyGrowth.Api.Auth;

public sealed class AuthEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/auth").WithTags("Auth");

        group.MapPost("/register", async (RegisterRequest request, AuthService auth, CancellationToken ct) =>
                Results.Created("/api/auth/me", await auth.RegisterAsync(request, ct)))
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Auth)
            .WithValidation<RegisterRequest>()
            .WithName("Register")
            .WithSummary("Register a new user account")
            .WithDescription("Creates a user account and, when email confirmation is enabled, starts the confirmation flow.")
            .Produces<AuthResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/login", async (LoginRequest request, AuthService auth, CancellationToken ct) =>
                Results.Ok(await auth.LoginAsync(request, ct)))
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Auth)
            .WithValidation<LoginRequest>()
            .WithName("Login")
            .WithSummary("Authenticate an account")
            .WithDescription("Returns an access-token and refresh-token pair for valid credentials.")
            .Produces<AuthResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/change-password", async (
            ChangePasswordRequest request,
            ICurrentUser currentUser,
            AuthService auth,
            CancellationToken ct) =>
        {
            if (currentUser.UserId is not { } userId)
            {
                throw new AppException(
                    StatusCodes.Status401Unauthorized,
                    "Unauthorized",
                    "Not authenticated.");
            }

            return Results.Ok(await auth.ChangePasswordAsync(userId, request, ct));
        })
            .RequireRateLimiting(RateLimitPolicies.Auth)
            .WithValidation<ChangePasswordRequest>()
            .WithName("ChangePassword")
            .WithSummary("Change the authenticated user's password")
            .WithDescription("Clears MustChangePassword and rotates authentication by revoking refresh tokens and returning a new token pair.")
            .Produces<AuthResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPost("/confirm-email", async (
            ConfirmEmailRequest request,
            AuthService auth,
            CancellationToken ct) =>
        {
            await auth.ConfirmEmailAsync(request.UserId, request.Token, ct);
            return Results.NoContent();
        })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Auth)
            .WithValidation<ConfirmEmailRequest>()
            .WithName("ConfirmEmail")
            .WithSummary("Confirm an account email address")
            .WithDescription("Consumes the email-confirmation token for the supplied user.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        group.MapPost("/resend-confirmation", async (
            ResendConfirmationRequest request,
            AuthService auth,
            CancellationToken ct) =>
        {
            await auth.ResendConfirmationAsync(request.Email, ct);
            return Results.NoContent();
        })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Auth)
            .WithValidation<ResendConfirmationRequest>()
            .WithName("ResendEmailConfirmation")
            .WithSummary("Resend an email-confirmation message")
            .WithDescription("The response is intentionally non-disclosing for account lookup results.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPost("/forgot-password", async (
            ForgotPasswordRequest request,
            AuthService auth,
            CancellationToken ct) =>
        {
            await auth.ForgotPasswordAsync(request.Email, ct);
            return Results.NoContent();
        })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Auth)
            .WithValidation<ForgotPasswordRequest>()
            .WithName("ForgotPassword")
            .WithSummary("Request a password-reset message")
            .WithDescription("Returns a generic success response and may send a reset message when password reset is enabled.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPost("/reset-password", async (
            ResetPasswordRequest request,
            AuthService auth,
            CancellationToken ct) =>
        {
            await auth.ResetPasswordAsync(request, ct);
            return Results.NoContent();
        })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Auth)
            .WithValidation<ResetPasswordRequest>()
            .WithName("ResetPassword")
            .WithSummary("Reset a password using an email-reset token")
            .WithDescription("Consumes the reset token and revokes existing authentication state when accepted.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        group.MapPost("/refresh", async (RefreshRequest request, AuthService auth, CancellationToken ct) =>
                Results.Ok(await auth.RefreshAsync(request, ct)))
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Auth)
            .WithValidation<RefreshRequest>()
            .WithName("RefreshAuth")
            .WithSummary("Rotate a refresh token and issue a new token pair")
            .WithDescription("The supplied refresh token is single-use; reuse revokes the user's refresh-token sessions.")
            .Produces<AuthResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapPost("/logout", async (LogoutRequest request, AuthService auth, CancellationToken ct) =>
            {
                await auth.LogoutAsync(request, ct);
                return Results.NoContent();
            })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Auth)
            .WithValidation<LogoutRequest>()
            .WithName("Logout")
            .WithSummary("Revoke the supplied refresh token")
            .WithDescription("Revokes only the refresh token submitted in the request.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapGet("/me", async (ICurrentUser currentUser, AuthService auth) =>
            {
                if (currentUser.UserId is not { } userId)
                {
                    throw new AppException(StatusCodes.Status401Unauthorized, "Unauthorized", "Not authenticated.");
                }

                UserResponse? user = await auth.GetUserAsync(userId);
                return user is null ? Results.Unauthorized() : Results.Ok(user);
            })
            .WithName("GetCurrentUser")
            .WithSummary("Get the authenticated user's profile")
            .WithDescription("Includes identity, roles, and whether a password change is required.")
            .Produces<UserResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);
    }
}
