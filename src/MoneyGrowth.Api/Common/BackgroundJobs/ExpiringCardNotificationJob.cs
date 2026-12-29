using System.Data;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MoneyGrowth.Api.Common.DatabaseCommands;
using MoneyGrowth.Api.Common.Observability;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.Notifications;
using MoneyGrowth.Api.Features.Settlements;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Common.BackgroundJobs;

public sealed class ExpiringCardNotificationJob(
    IServiceScopeFactory scopeFactory,
    IOptions<NotificationSettings> settings,
    TimeProvider timeProvider,
    IHostEnvironment environment,
    MoneyGrowthMetrics metrics,
    ILogger<ExpiringCardNotificationJob> logger) : BackgroundService
{
    private static readonly SemaphoreSlim BatchLock = new(1, 1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (environment.IsEnvironment("Testing"))
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessBatchAsync(stoppingToken);
                await Task.Delay(TimeSpan.FromMinutes(settings.Value.JobIntervalMinutes), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Expiring-card notification job failed.");
                await Task.Delay(TimeSpan.FromMinutes(settings.Value.JobIntervalMinutes), stoppingToken);
            }
        }
    }

    public async Task<int> ProcessBatchAsync(CancellationToken ct = default)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        int processed = 0;
        await BatchLock.WaitAsync(ct);
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            INotificationDeliveryService delivery =
                scope.ServiceProvider.GetRequiredService<INotificationDeliveryService>();
            DateTimeOffset now = timeProvider.GetUtcNow();
            DateTimeOffset latestExpiry = now.AddDays(7);
            IQueryable<UserCard> activeCards = db.UserCards
                .AsNoTracking()
                .Where(card =>
                    card.Status == UserCardStatus.Active &&
                    card.ExpiresAt != null &&
                    card.Balances.Any(balance => balance.RemainingAmount > 0));
            List<Guid> candidateIds;
            if (db.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
            {
                List<UserCard> possibleCards = await activeCards.ToListAsync(ct);
                List<CardExpiryNotification> records = await db.CardExpiryNotifications
                    .AsNoTracking()
                    .ToListAsync(ct);
                HashSet<Guid> recordedSevenDayCards = records
                    .Where(record => record.ThresholdDays == 7)
                    .Select(record => record.CardId)
                    .ToHashSet();
                HashSet<Guid> recordedOneDayCards = records
                    .Where(record => record.ThresholdDays == 1)
                    .Select(record => record.CardId)
                    .ToHashSet();

                candidateIds = possibleCards
                    .Where(card => card.ExpiresAt is { } expiresAt &&
                        expiresAt > now &&
                        expiresAt <= latestExpiry &&
                        (!recordedSevenDayCards.Contains(card.Id) ||
                         (expiresAt <= now.AddDays(1) &&
                          !recordedOneDayCards.Contains(card.Id))))
                    .OrderBy(card => card.ExpiresAt)
                    .ThenBy(card => card.Id)
                    .Take(settings.Value.ExpiryBatchSize)
                    .Select(card => card.Id)
                    .ToList();
            }
            else
            {
                candidateIds = await activeCards
                    .Where(card =>
                        card.ExpiresAt > now &&
                        card.ExpiresAt <= latestExpiry &&
                        (!db.CardExpiryNotifications.Any(record =>
                            record.CardId == card.Id && record.ThresholdDays == 7) ||
                         (card.ExpiresAt <= now.AddDays(1) &&
                          !db.CardExpiryNotifications.Any(record =>
                              record.CardId == card.Id && record.ThresholdDays == 1))))
                    .OrderBy(card => card.ExpiresAt)
                    .ThenBy(card => card.Id)
                    .Take(settings.Value.ExpiryBatchSize)
                    .Select(card => card.Id)
                    .ToListAsync(ct);
            }

            foreach (Guid cardId in candidateIds)
            {
                Guid? notificationId = await ProcessCardAsync(db, cardId, now, ct);
                processed++;
                if (notificationId is { } id)
                {
                    await delivery.DeliverAsync(id, ct);
                }
            }

            return processed;
        }

        finally
        {
            BatchLock.Release();
            stopwatch.Stop();
            metrics.RecordJobDuration("expiring-card-notifications", stopwatch.Elapsed);
        }
    }

    private async Task<Guid?> ProcessCardAsync(
        AppDbContext db,
        Guid cardId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        try
        {
            return await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
            {
                UserCard? card = await db.UserCards
                    .Include(item => item.Balances)
                    .FirstOrDefaultAsync(item => item.Id == cardId, ct);
                if (card is null ||
                    card.Status != UserCardStatus.Active ||
                    card.ExpiresAt is not { } expiresAt ||
                    expiresAt <= now ||
                    card.Balances.All(balance => balance.RemainingAmount <= 0))
                {
                    return null;
                }

                List<CardExpiryNotification> existing = await db.CardExpiryNotifications
                    .Where(record => record.CardId == cardId)
                    .ToListAsync(ct);
                HashSet<int> recordedThresholds = existing
                    .Select(record => record.ThresholdDays)
                    .ToHashSet();
                int[] dueThresholds = [7, 1];
                var records = new List<CardExpiryNotification>();
                var eligibleThresholds = new List<int>();
                TimeSpan grace = TimeSpan.FromHours(settings.Value.ExpiryGraceHours);

                foreach (int thresholdDays in dueThresholds)
                {
                    if (recordedThresholds.Contains(thresholdDays))
                    {
                        continue;
                    }

                    DateTimeOffset thresholdAt = expiresAt.AddDays(-thresholdDays);
                    if (now < thresholdAt)
                    {
                        continue;
                    }

                    bool activatedAfterSevenDayThreshold =
                        thresholdDays == 7 &&
                        card.ActivatedAt is { } activatedAt &&
                        activatedAt > thresholdAt;
                    bool withinGrace = now - thresholdAt <= grace;
                    if (withinGrace && !activatedAfterSevenDayThreshold)
                    {
                        eligibleThresholds.Add(thresholdDays);
                    }
                    else
                    {
                        records.Add(CreateExpiryRecord(cardId, thresholdDays, ExpiryNotificationStatus.Skipped, now));
                    }
                }

                Guid? notificationId = null;
                if (eligibleThresholds.Count > 0)
                {
                    int selectedThreshold = eligibleThresholds.Min();
                    foreach (int thresholdDays in eligibleThresholds)
                    {
                        if (thresholdDays != selectedThreshold)
                        {
                            records.Add(CreateExpiryRecord(cardId, thresholdDays, ExpiryNotificationStatus.Skipped, now));
                        }
                    }

                    DateOnly cairoExpiryDate = CairoPeriodResolver.CairoDate(expiresAt);
                    Notification notification = NotificationFactory.CardExpiring(
                        card,
                        selectedThreshold,
                        cairoExpiryDate,
                        now);
                    db.Notifications.Add(notification);
                    records.Add(CreateExpiryRecord(cardId, selectedThreshold, ExpiryNotificationStatus.Sent, now));
                    notificationId = notification.Id;
                }

                if (records.Count == 0)
                {
                    return null;
                }

                db.CardExpiryNotifications.AddRange(records);
                await db.SaveChangesAsync(ct);
                return notificationId;
            }, ct, IsolationLevel.Serializable);
        }
        catch (DbUpdateException exception) when (
            DatabaseExceptionClassifier.IsUniqueViolation(exception) ||
            DatabaseExceptionClassifier.IsSnapshotConflict(exception))
        {
            logger.LogWarning(
                exception,
                "Expiry notification write conflicted. IsUniqueViolation={IsUniqueViolation}",
                DatabaseExceptionClassifier.IsUniqueViolation(exception));
            return null;
        }
    }

    private static CardExpiryNotification CreateExpiryRecord(
        Guid cardId,
        int thresholdDays,
        ExpiryNotificationStatus status,
        DateTimeOffset now)
        => new()
        {
            CardId = cardId,
            ThresholdDays = thresholdDays,
            Status = status,
            CreatedAt = now
        };
}
