using MoneyGrowth.Api.Common.Pagination;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.Notifications;

/// <summary>One notification belonging to the authenticated user.</summary>
public sealed record NotificationResponse(
    Guid Id,
    NotificationType Type,
    string Title,
    string TitleAr,
    string Body,
    string BodyAr,
    string DataJson,
    bool IsRead,
    DateTimeOffset? ReadAt,
    DateTimeOffset CreatedAt);

/// <summary>Registers or refreshes the authenticated user's push-device binding.</summary>
public sealed record RegisterDeviceRequest(string Token, DevicePlatform Platform);

public interface INotificationService
{
    Task<PagedResult<NotificationResponse>> GetAsync(
        Guid userId,
        bool unreadOnly,
        int? page,
        int? pageSize,
        CancellationToken ct);

    Task<bool> MarkReadAsync(Guid userId, Guid notificationId, CancellationToken ct);
    Task MarkAllReadAsync(Guid userId, CancellationToken ct);
    Task<int> GetUnreadCountAsync(Guid userId, CancellationToken ct);
}

public interface IDeviceTokenService
{
    Task RegisterAsync(Guid userId, RegisterDeviceRequest request, CancellationToken ct);
    Task DeactivateAsync(Guid userId, string token, CancellationToken ct);
}

public interface INotificationDeliveryService
{
    Task DeliverAsync(Guid notificationId, CancellationToken ct);
}

public sealed record PushNotificationPayload(
    NotificationType Type,
    string Title,
    string TitleAr,
    string Body,
    string BodyAr,
    string DataJson);

public enum PushSendResult
{
    Sent,
    InvalidToken
}

public interface IPushSender
{
    Task<PushSendResult> SendAsync(
        string deviceToken,
        PushNotificationPayload payload,
        CancellationToken ct);
}
