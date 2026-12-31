using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Common.Pagination;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.Notifications;

public sealed class NotificationService(AppDbContext db, TimeProvider timeProvider) : INotificationService
{
    public async Task<PagedResult<NotificationResponse>> GetAsync(
        Guid userId,
        bool unreadOnly,
        int? page,
        int? pageSize,
        CancellationToken ct)
    {
        IQueryable<Notification> query = db.Notifications
            .AsNoTracking()
            .Where(notification => notification.UserId == userId);

        if (unreadOnly)
        {
            query = query.Where(notification => !notification.IsRead);
        }

        PagedResult<Notification> result = await query
            .OrderByDescending(notification => notification.CreatedAt)
            .ThenByDescending(notification => notification.Id)
            .ToPagedResultAsync(page, pageSize, ct);
        return result.Map(ToResponse);
    }

    public async Task<bool> MarkReadAsync(Guid userId, Guid notificationId, CancellationToken ct)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        int updated = await db.Notifications
            .Where(notification =>
                notification.Id == notificationId &&
                notification.UserId == userId &&
                !notification.IsRead)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(notification => notification.IsRead, true)
                    .SetProperty(notification => notification.ReadAt, now),
                ct);
        if (updated > 0)
        {
            return true;
        }

        return await db.Notifications.AnyAsync(
            notification => notification.Id == notificationId && notification.UserId == userId,
            ct);
    }

    public async Task MarkAllReadAsync(Guid userId, CancellationToken ct)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        await db.Notifications
            .Where(notification => notification.UserId == userId && !notification.IsRead)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(notification => notification.IsRead, true)
                    .SetProperty(notification => notification.ReadAt, now),
                ct);
    }

    public Task<int> GetUnreadCountAsync(Guid userId, CancellationToken ct)
        => db.Notifications.CountAsync(
            notification => notification.UserId == userId && !notification.IsRead,
            ct);

    private static NotificationResponse ToResponse(Notification notification)
        => new(
            notification.Id,
            notification.Type,
            notification.Title,
            notification.TitleAr,
            notification.Body,
            notification.BodyAr,
            notification.DataJson,
            notification.IsRead,
            notification.ReadAt,
            notification.CreatedAt);
}
