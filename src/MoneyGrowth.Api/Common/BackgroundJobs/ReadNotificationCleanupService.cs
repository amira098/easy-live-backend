using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MoneyGrowth.Api.Common.Observability;
using MoneyGrowth.Api.Features.Notifications;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Common.BackgroundJobs;

public sealed class ReadNotificationCleanupService(
    IServiceScopeFactory scopeFactory,
    IOptions<NotificationSettings> settings,
    TimeProvider timeProvider,
    IHostEnvironment environment,
    MoneyGrowthMetrics metrics,
    ILogger<ReadNotificationCleanupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!environment.IsEnvironment("Testing"))
        {
            try
            {
                await CleanupAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Initial read-notification cleanup failed.");
            }
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromHours(24), stoppingToken);
                await CleanupAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Scheduled read-notification cleanup failed.");
            }
        }
    }

    public async Task<int> CleanupAsync(CancellationToken ct = default)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            DateTimeOffset cutoff = timeProvider.GetUtcNow().AddDays(-settings.Value.ReadRetentionDays);
            int deleted = await db.Notifications
                .Where(notification => notification.IsRead && notification.CreatedAt < cutoff)
                .ExecuteDeleteAsync(ct);

            if (deleted > 0)
            {
                logger.LogInformation("Deleted {ReadNotificationCount} read notifications past retention.", deleted);
            }

            return deleted;
        }
        finally
        {
            stopwatch.Stop();
            metrics.RecordJobDuration("read-notification-retention", stopwatch.Elapsed);
        }
    }
}
