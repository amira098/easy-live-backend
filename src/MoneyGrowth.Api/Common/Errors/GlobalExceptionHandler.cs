using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Common.DatabaseCommands;
using MoneyGrowth.Api.Common.Observability;

namespace MoneyGrowth.Api.Common.Errors;

/// <summary>Turns unhandled exceptions into RFC 7807 problem responses and hides internals outside Development.</summary>
public sealed class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    IHostEnvironment environment,
    MoneyGrowthMetrics metrics,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public const int ClientClosedRequest = 499;

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        int status;
        string title;
        string? detail;

        switch (exception)
        {
            case AppException appException:
                status = appException.StatusCode;
                title = appException.Title;
                detail = appException.Message;
                logger.LogInformation("Handled application exception {StatusCode}: {Message}", status, exception.Message);
                break;

            case OperationCanceledException when httpContext.RequestAborted.IsCancellationRequested:
                // The client went away; nobody is listening for a body.
                httpContext.Response.StatusCode = ClientClosedRequest;
                logger.LogInformation("Request was cancelled by the client.");
                return true;

            case DbUpdateConcurrencyException:
                status = StatusCodes.Status409Conflict;
                title = "Conflict";
                detail = "The resource was modified by another request. Reload it and try again.";
                metrics.RecordConcurrencyConflict();
                logger.LogWarning(exception, "Concurrency conflict.");
                break;

            case Exception when DatabaseExceptionClassifier.IsUniqueViolation(exception):
                status = StatusCodes.Status409Conflict;
                title = "Conflict";
                detail = "The request conflicts with an existing resource.";
                logger.LogWarning(exception, "Unique constraint conflict.");
                break;

            default:
                status = StatusCodes.Status500InternalServerError;
                title = "An unexpected error occurred";
                detail = environment.IsDevelopment() ? exception.ToString() : null;
                logger.LogError(
                    exception,
                    "Unhandled exception. ExceptionType={ExceptionType} SqlErrorNumber={SqlErrorNumber} CorrelationId={CorrelationId}",
                    exception.GetType().FullName,
                    DatabaseExceptionClassifier.GetSqlErrorNumber(exception),
                    httpContext.TraceIdentifier);
                break;
        }

        httpContext.Response.StatusCode = status;

        var problemDetails = new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = detail,
            Instance = httpContext.Request.Path
        };
        problemDetails.Extensions["correlationId"] = httpContext.TraceIdentifier;
        if (exception is AppException handledException)
        {
            if (handledException.Code is { } code)
            {
                problemDetails.Extensions["code"] = code;
            }

            if (handledException.RetryAfterSeconds is { } retryAfterSeconds)
            {
                httpContext.Response.Headers.RetryAfter = retryAfterSeconds.ToString();
            }
        }

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = problemDetails
        });
    }
}
