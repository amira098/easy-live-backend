using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.Notifications;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Common.BackgroundJobs;

public sealed class CardExpiryJob(
    IServiceScopeFactory scopeFactory,
    IOptions<NotificationSettings> settings,
    TimeProvider timeProvider,
    IHostEnvironment environment,
    ILogger<CardExpiryJob> logger) : BackgroundService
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
                await Task.Delay(
                    TimeSpan.FromMinutes(settings.Value.CardExpiryJobIntervalMinutes),
                    stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Card expiry job failed.");
                await Task.Delay(
                    TimeSpan.FromMinutes(settings.Value.CardExpiryJobIntervalMinutes),
                    stoppingToken);
            }
        }
    }

    public async Task<int> ProcessBatchAsync(CancellationToken ct = default)
    {
        await BatchLock.WaitAsync(ct);
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            DateTimeOffset now = timeProvider.GetUtcNow();
            int markedCount;
            int notificationCount;

            await using (IDbContextTransaction transaction =
                await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct))
            {
                if (db.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
                {
                    (markedCount, notificationCount) =
                        await ProcessSqliteBatchAsync(db, now, ct);
                }
                else
                {
                    (markedCount, notificationCount) =
                        await ProcessSqlServerBatchAsync(db, now, ct);
                }

                await transaction.CommitAsync(ct);
            }

            logger.LogInformation(
                "Card expiry job marked {MarkedCount} cards and created {NotificationCount} notifications.",
                markedCount,
                notificationCount);
            return markedCount;
        }
        finally
        {
            BatchLock.Release();
        }
    }

    private async Task<(int MarkedCount, int NotificationCount)> ProcessSqlServerBatchAsync(
        AppDbContext db,
        DateTimeOffset now,
        CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        DbConnection connection = db.Database.GetDbConnection();
        await using DbCommand command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText =
            "UPDATE TOP (@BatchSize) [UserCards] " +
            "SET [Status] = @ExpiredStatus " +
            "OUTPUT inserted.[Id], inserted.[UserId] " +
            "WHERE [Status] = @ActiveStatus AND [ExpiresAt] <= @Now;";

        AddParameter(command, "@BatchSize", settings.Value.CardExpiryBatchSize, DbType.Int32);
        AddParameter(command, "@ExpiredStatus", nameof(UserCardStatus.Expired), DbType.String);
        AddParameter(command, "@ActiveStatus", nameof(UserCardStatus.Active), DbType.String);
        AddParameter(command, "@Now", now, DbType.DateTimeOffset);

        var notifications = new List<Notification>();
        await using DbDataReader reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            Guid cardId = reader.GetGuid(0);
            Guid userId = reader.GetGuid(1);
            notifications.Add(NotificationFactory.CardExpired(userId, cardId, now));
        }

        db.Notifications.AddRange(notifications);
        await db.SaveChangesAsync(ct);
        return (notifications.Count, notifications.Count);
    }

    private async Task<(int MarkedCount, int NotificationCount)> ProcessSqliteBatchAsync(
        AppDbContext db,
        DateTimeOffset now,
        CancellationToken ct)
    {
        List<UserCard> possibleCards = await db.UserCards
            .Where(card =>
                card.Status == UserCardStatus.Active &&
                card.ExpiresAt != null)
            .ToListAsync(ct);
        List<UserCard> candidates = possibleCards
            .Where(card => card.ExpiresAt <= now)
            .OrderBy(card => card.Id)
            .Take(settings.Value.CardExpiryBatchSize)
            .ToList();
        if (candidates.Count == 0)
        {
            return (0, 0);
        }

        Guid[] candidateIds = candidates.Select(card => card.Id).ToArray();
        int markedCount = await db.UserCards
            .Where(card =>
                candidateIds.Contains(card.Id) &&
                card.Status == UserCardStatus.Active)
            .ExecuteUpdateAsync(
                update => update.SetProperty(
                    card => card.Status,
                    UserCardStatus.Expired),
                ct);

        var notifications = candidates
            .Select(card => NotificationFactory.CardExpired(card.UserId, card.Id, now))
            .ToList();
        db.Notifications.AddRange(notifications);
        await db.SaveChangesAsync(ct);
        return (markedCount, notifications.Count);
    }

    private static void AddParameter(
        DbCommand command,
        string name,
        object value,
        DbType type)
    {
        DbParameter parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        parameter.DbType = type;
        command.Parameters.Add(parameter);
    }
}
