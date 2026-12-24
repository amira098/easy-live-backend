using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Common.BackgroundJobs;

public sealed class ExpiredRefreshTokenCleanupService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    IHostEnvironment environment,
    ILogger<ExpiredRefreshTokenCleanupService> logger) : BackgroundService
{
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromHours(24);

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
                logger.LogError(exception, "Initial refresh-token cleanup failed.");
            }
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(CleanupInterval, stoppingToken);
                await CleanupAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Scheduled refresh-token cleanup failed.");
            }
        }
    }

    public async Task<int> CleanupAsync(CancellationToken cancellationToken = default)
    {
        DateTimeOffset cutoff = timeProvider.GetUtcNow().AddDays(-30);

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        List<RefreshToken> tokens = await db.RefreshTokens.ToListAsync(cancellationToken);
        List<RefreshToken> expiredOrRevoked = tokens
            .Where(token => token.ExpiresAt < cutoff ||
                (token.RevokedAt is not null && token.RevokedAt < cutoff))
            .ToList();

        db.RefreshTokens.RemoveRange(expiredOrRevoked);
        int deleted = await db.SaveChangesAsync(cancellationToken);

        if (deleted > 0)
        {
            logger.LogInformation(
                "Deleted {DeletedRefreshTokenCount} expired or revoked refresh tokens older than 30 days.",
                deleted);
        }

        return deleted;
    }
}
