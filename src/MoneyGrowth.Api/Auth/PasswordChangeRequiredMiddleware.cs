using Microsoft.AspNetCore.Mvc;
using MoneyGrowth.Api.Common.Errors;

namespace MoneyGrowth.Api.Auth;

public sealed class PasswordChangeRequiredMiddleware(
    RequestDelegate next,
    IProblemDetailsService problemDetailsService)
{
    public const string UserStateKey = "MoneyGrowth.MustChangePassword";

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated == true &&
            context.Items.TryGetValue(UserStateKey, out object? value) &&
            value is true &&
            !IsAllowed(context))
        {
            var exception = new AppException(
                StatusCodes.Status403Forbidden,
                "Forbidden",
                "A password change is required before using this endpoint.",
                "PasswordChangeRequired");
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            var problemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Forbidden",
                Detail = exception.Message,
                Instance = context.Request.Path
            };
            problemDetails.Extensions["code"] = exception.Code;
            problemDetails.Extensions["correlationId"] = context.TraceIdentifier;
            await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = context,
                Exception = exception,
                ProblemDetails = problemDetails
            });
            return;
        }

        await next(context);
    }

    private static bool IsAllowed(HttpContext context)
        => context.Request.Method == HttpMethods.Post &&
            (context.Request.Path.Equals("/api/auth/change-password", StringComparison.OrdinalIgnoreCase) ||
             context.Request.Path.Equals("/api/auth/logout", StringComparison.OrdinalIgnoreCase) ||
             context.Request.Path.Equals("/api/auth/refresh", StringComparison.OrdinalIgnoreCase)) ||
           context.Request.Method == HttpMethods.Get &&
            context.Request.Path.Equals("/api/auth/me", StringComparison.OrdinalIgnoreCase);
}
