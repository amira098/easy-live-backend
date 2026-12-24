using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Validation;
using HttpResults = Microsoft.AspNetCore.Http.HttpResults;

namespace MoneyGrowth.Api.Features.Notifications;

public sealed class NotificationEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder notifications = app.MapGroup("/api/notifications")
            .WithTags("Notifications");

        notifications.MapGet("/", async (
            ICurrentUser currentUser,
            bool? unreadOnly,
            int? page,
            int? pageSize,
            INotificationService service,
            CancellationToken ct) =>
        {
            Guid userId = RequireUserId(currentUser);
            return Results.Ok(await service.GetAsync(
                userId,
                unreadOnly ?? false,
                page,
                pageSize,
                ct));
        })
            .WithName("GetNotifications")
            .WithSummary("Get the authenticated user's notifications")
            .Produces<Common.Pagination.PagedResult<NotificationResponse>>();

        notifications.MapPost("/{id:guid}/read", async Task<HttpResults.Results<HttpResults.NoContent, HttpResults.NotFound>> (
            Guid id,
            ICurrentUser currentUser,
            INotificationService service,
            CancellationToken ct) =>
        {
            bool found = await service.MarkReadAsync(RequireUserId(currentUser), id, ct);
            return found ? TypedResults.NoContent() : TypedResults.NotFound();
        })
            .WithName("MarkNotificationRead")
            .WithSummary("Mark one of the authenticated user's notifications as read")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status404NotFound);

        notifications.MapPost("/read-all", async (
            ICurrentUser currentUser,
            INotificationService service,
            CancellationToken ct) =>
        {
            await service.MarkAllReadAsync(RequireUserId(currentUser), ct);
            return Results.NoContent();
        })
            .WithName("MarkAllNotificationsRead")
            .WithSummary("Mark all of the authenticated user's notifications as read")
            .Produces(StatusCodes.Status204NoContent);

        notifications.MapGet("/unread-count", async (
            ICurrentUser currentUser,
            INotificationService service,
            CancellationToken ct) =>
            Results.Ok(new UnreadNotificationCountResponse(
                await service.GetUnreadCountAsync(RequireUserId(currentUser), ct))))
            .WithName("GetUnreadNotificationCount")
            .WithSummary("Get the authenticated user's unread-notification count")
            .Produces<UnreadNotificationCountResponse>();

        app.MapPost("/api/devices", async (
            RegisterDeviceRequest request,
            ICurrentUser currentUser,
            IDeviceTokenService service,
            CancellationToken ct) =>
        {
            await service.RegisterAsync(RequireUserId(currentUser), request, ct);
            return Results.NoContent();
        })
            .WithValidation<RegisterDeviceRequest>()
            .WithTags("Devices")
            .WithName("RegisterDevice")
            .WithSummary("Register or refresh a push device for the authenticated user")
            .Produces(StatusCodes.Status204NoContent);

        app.MapDelete("/api/devices/{token}", async (
            string token,
            ICurrentUser currentUser,
            IDeviceTokenService service,
            CancellationToken ct) =>
        {
            await service.DeactivateAsync(RequireUserId(currentUser), token, ct);
            return Results.NoContent();
        })
            .WithTags("Devices")
            .WithName("DeleteDevice")
            .WithSummary("Deactivate the authenticated user's push device")
            .Produces(StatusCodes.Status204NoContent);
    }

    private static Guid RequireUserId(ICurrentUser currentUser)
        => currentUser.UserId ?? throw new AppException(
            StatusCodes.Status401Unauthorized,
            "Unauthorized",
            "Not authenticated.");
}

/// <summary>The number of unread notifications for the authenticated user.</summary>
public sealed record UnreadNotificationCountResponse(int Count);
