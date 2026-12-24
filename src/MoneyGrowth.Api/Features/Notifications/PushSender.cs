using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.Notifications;

public sealed class LoggingPushSender(ILogger<LoggingPushSender> logger) : IPushSender
{
    public Task<PushSendResult> SendAsync(
        string deviceToken,
        PushNotificationPayload payload,
        CancellationToken ct)
    {
        logger.LogDebug(
            "Push delivery extension invoked for notification type {NotificationType}; no provider is configured.",
            payload.Type);
        return Task.FromResult(PushSendResult.Sent);
    }
}

public sealed class NotificationDeliveryService(
    AppDbContext db,
    IPushSender sender,
    ILogger<NotificationDeliveryService> logger) : INotificationDeliveryService
{
    public async Task DeliverAsync(Guid notificationId, CancellationToken ct)
    {
        Notification? notification = await db.Notifications
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == notificationId, ct);
        if (notification is null)
        {
            return;
        }

        List<DeviceToken> devices = await db.DeviceTokens
            .Where(device => device.UserId == notification.UserId && device.IsActive)
            .ToListAsync(ct);
        var payload = new PushNotificationPayload(
            notification.Type,
            notification.Title,
            notification.TitleAr,
            notification.Body,
            notification.BodyAr,
            notification.DataJson);
        var invalidTokens = new List<Guid>();

        foreach (DeviceToken device in devices)
        {
            if (await sender.SendAsync(device.Token, payload, ct) == PushSendResult.InvalidToken)
            {
                invalidTokens.Add(device.Id);
            }
        }

        if (invalidTokens.Count > 0)
        {
            await db.DeviceTokens
                .Where(device => invalidTokens.Contains(device.Id))
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(device => device.IsActive, false),
                    ct);
            logger.LogInformation(
                "Deactivated {InvalidDeviceTokenCount} device tokens reported invalid by the push provider.",
                invalidTokens.Count);
        }
    }
}
