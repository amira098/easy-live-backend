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
            .Produces<AuthResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/login", async (LoginRequest request, AuthService auth, CancellationToken ct) =>
                Results.Ok(await auth.LoginAsync(request, ct)))
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Auth)
            .WithValidation<LoginRequest>()
            .Produces<AuthResponse>()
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
            .Produces<AuthResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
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
            .Produces(StatusCodes.Status204NoContent)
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
            .Produces(StatusCodes.Status204NoContent)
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
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        group.MapPost("/refresh", async (RefreshRequest request, AuthService auth, CancellationToken ct) =>
                Results.Ok(await auth.RefreshAsync(request, ct)))
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Auth)
            .WithValidation<RefreshRequest>()
            .Produces<AuthResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapPost("/logout", async (LogoutRequest request, AuthService auth, CancellationToken ct) =>
            {
                await auth.LogoutAsync(request, ct);
                return Results.NoContent();
            })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Auth)
            .WithValidation<LogoutRequest>()
            .Produces(StatusCodes.Status204NoContent);

        group.MapGet("/me", async (ICurrentUser currentUser, AuthService auth) =>
            {
                if (currentUser.UserId is not { } userId)
                {
                    throw new AppException(StatusCodes.Status401Unauthorized, "Unauthorized", "Not authenticated.");
                }

                UserResponse? user = await auth.GetUserAsync(userId);
                return user is null ? Results.Unauthorized() : Results.Ok(user);
            })
            .Produces<UserResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);
    }
}
