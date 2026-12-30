using System.Data;
using System.Reflection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MoneyGrowth.Api.Common.BackgroundJobs;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.AdminDashboard;
using MoneyGrowth.Api.Features.Notifications;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

public sealed class ExpiringCardNotificationJobTests
{
    [SqlServerFact]
    public async Task CardExpiryJob_RunsWithRetryingStrategyAndCreatesOneExpiryNotification()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        using var factory = new SqlServerApiFactory(database.ConnectionString);
        Guid cardId = Guid.CreateVersion7();
        Guid userId;

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            UserManager<AppUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            string email = $"sql-expiry-{Guid.NewGuid():N}@example.com";
            var user = new AppUser { Email = email, UserName = email, EmailConfirmed = true };
            IdentityResult created = await users.CreateAsync(user, "UserPass1");
            Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Description)));
            userId = user.Id;

            DateTimeOffset now = DateTimeOffset.UtcNow;
            db.UserCards.Add(new UserCard
            {
                Id = cardId,
                UserId = userId,
                CardPlanId = Guid.CreateVersion7(),
                CardPlanGroupId = Guid.CreateVersion7(),
                PurchasedAt = now.AddDays(-30),
                ActivatedAt = now.AddDays(-30),
                ExpiresAt = now.AddMinutes(-5),
                Status = UserCardStatus.Active,
                PricePaid = 10m,
                PlanName = "SQL expiry test card",
                GroupName = "SQL expiry tests",
                EntitlementsSnapshot = "[]",
                CreatedAt = now.AddDays(-30)
            });
            db.UserCardBalances.Add(new UserCardBalance
            {
                UserCardId = cardId,
                Kind = CardPlanEntitlementKind.GoodsCredit,
                InitialAmount = 10m,
                RemainingAmount = 10m,
                RowVersion = [1],
                CreatedAt = now.AddDays(-30)
            });
            await db.SaveChangesAsync();
            Assert.True(db.Database.CreateExecutionStrategy().RetriesOnFailure);
        }

        CardExpiryJob job = factory.Services.GetRequiredService<CardExpiryJob>();
        Assert.Equal(1, await job.ProcessBatchAsync());

        using IServiceScope verifyScope = factory.Services.CreateScope();
        AppDbContext verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(
            UserCardStatus.Expired,
            await verifyDb.UserCards
                .Where(card => card.Id == cardId)
                .Select(card => card.Status)
                .SingleAsync());
        Assert.Equal(1, await verifyDb.Notifications.CountAsync(notification =>
            notification.UserId == userId &&
            notification.Type == NotificationType.CardExpired));
    }

    [SqlServerFact]
    public async Task CardExpiryJob_ExpiresEveryMatchingCardInOneBatchWithoutMars()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        using var factory = new SqlServerApiFactory(database.ConnectionString);
        Guid[] cardIds = await AddExpiredSqlServerCardsAsync(factory, 3);
        CardExpiryJob job = factory.Services.GetRequiredService<CardExpiryJob>();

        int marked = await job.ProcessBatchAsync();

        Assert.Equal(3, marked);
        await AssertExpiredExactlyOnceAsync(factory, cardIds);
    }

    [SqlServerFact]
    public async Task CardExpiryJob_SecondBatchChangesNothing()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        using var factory = new SqlServerApiFactory(database.ConnectionString);
        Guid[] cardIds = await AddExpiredSqlServerCardsAsync(factory, 3);
        CardExpiryJob job = factory.Services.GetRequiredService<CardExpiryJob>();

        Assert.Equal(3, await job.ProcessBatchAsync());
        Assert.Equal(0, await job.ProcessBatchAsync());

        await AssertExpiredExactlyOnceAsync(factory, cardIds);
    }

    [SqlServerFact]
    public async Task CardExpiryJob_TwoParallelRunsExpireEachCardOnce()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        using var factory = new SqlServerApiFactory(database.ConnectionString);
        Guid[] cardIds = await AddExpiredSqlServerCardsAsync(factory, 3);
        CardExpiryJob job = factory.Services.GetRequiredService<CardExpiryJob>();

        int[] marked = await Task.WhenAll(
            Task.Run(() => job.ProcessBatchAsync()),
            Task.Run(() => job.ProcessBatchAsync()));

        Assert.Equal(3, marked.Sum());
        await AssertExpiredExactlyOnceAsync(factory, cardIds);
    }

    /// <summary>
    /// The job's in-process lock serializes runs inside one process. This test plays a second API instance: it runs
    /// the job's SQL Server batch outside that lock and holds the transaction open until the real job is blocked.
    /// </summary>
    [SqlServerFact]
    public async Task CardExpiryJob_OverlappingInstancesExpireEachCardOnce()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        using var factory = new SqlServerApiFactory(database.ConnectionString);
        Guid[] cardIds = await AddExpiredSqlServerCardsAsync(factory, 3);
        CardExpiryJob job = factory.Services.GetRequiredService<CardExpiryJob>();
        MethodInfo processBatch = typeof(CardExpiryJob).GetMethod(
            "ProcessSqlServerBatchAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        using IServiceScope otherInstance = factory.Services.CreateScope();
        AppDbContext otherDb = otherInstance.ServiceProvider.GetRequiredService<AppDbContext>();
        Task<int>? realRun = null;
        int otherMarked = await otherDb.ExecuteInExecutionStrategyTransactionAsync(async () =>
        {
            (int markedCount, _) = await (Task<(int MarkedCount, int NotificationCount)>)processBatch.Invoke(
                job,
                [otherDb, DateTimeOffset.UtcNow, CancellationToken.None])!;
            realRun = Task.Run(() => job.ProcessBatchAsync());
            await WaitForBlockedSessionAsync(database.ConnectionString);
            Assert.False(realRun.IsCompleted);
            return markedCount;
        }, CancellationToken.None, IsolationLevel.ReadCommitted);

        Assert.Equal(3, otherMarked);
        Assert.Equal(0, await realRun!);
        await AssertExpiredExactlyOnceAsync(factory, cardIds);
    }

    [Fact]
    public async Task CardExpiryJob_MarksOnlyPastExpiryActiveCardsAndIsIdempotent()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        using var factory = new ApiFactory();
        factory.ConfigureTestSettings(timeProvider: clock);
        using HttpClient client = factory.CreateClient();

        Guid activePast = await AddCardAsync(
            factory,
            clock,
            UserCardStatus.Active,
            10m,
            clock.GetUtcNow().AddMinutes(-1));
        Guid activeFuture = await AddCardAsync(
            factory,
            clock,
            UserCardStatus.Active,
            10m,
            clock.GetUtcNow().AddHours(1));
        Guid cancelledPast = await AddCardAsync(
            factory,
            clock,
            UserCardStatus.Cancelled,
            10m,
            clock.GetUtcNow().AddMinutes(-1));
        Guid pendingPast = await AddCardAsync(
            factory,
            clock,
            UserCardStatus.PendingPayment,
            10m,
            clock.GetUtcNow().AddMinutes(-1));
        Guid noExpiry = await AddCardAsync(
            factory,
            clock,
            UserCardStatus.Active,
            10m,
            null);

        CardExpiryJob job = factory.Services.GetRequiredService<CardExpiryJob>();
        Assert.Equal(1, await job.ProcessBatchAsync());
        Assert.Equal(0, await job.ProcessBatchAsync());

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Dictionary<Guid, UserCardStatus> statuses = await db.UserCards
            .Where(card => new[] { activePast, activeFuture, cancelledPast, pendingPast, noExpiry }
                .Contains(card.Id))
            .ToDictionaryAsync(card => card.Id, card => card.Status);
        Assert.Equal(UserCardStatus.Expired, statuses[activePast]);
        Assert.Equal(UserCardStatus.Active, statuses[activeFuture]);
        Assert.Equal(UserCardStatus.Cancelled, statuses[cancelledPast]);
        Assert.Equal(UserCardStatus.PendingPayment, statuses[pendingPast]);
        Assert.Equal(UserCardStatus.Active, statuses[noExpiry]);
        Assert.Equal(1, await db.Notifications.CountAsync(item =>
            item.Type == NotificationType.CardExpired));
        Assert.False(await db.AdminAuditLogs.AnyAsync());
    }

    [Fact]
    public async Task CardExpiryJob_ParallelRunsMarkOnceAndCreateOneNotification()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        using var factory = new ApiFactory();
        factory.ConfigureTestSettings(timeProvider: clock);
        using HttpClient client = factory.CreateClient();
        Guid cardId = await AddCardAsync(
            factory,
            clock,
            UserCardStatus.Active,
            10m,
            clock.GetUtcNow().AddMinutes(-1));

        CardExpiryJob job = factory.Services.GetRequiredService<CardExpiryJob>();
        int[] counts = await Task.WhenAll(
            job.ProcessBatchAsync(),
            job.ProcessBatchAsync());

        Assert.Equal(1, counts.Sum());
        Assert.Contains(1, counts);
        Assert.Contains(0, counts);
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(UserCardStatus.Expired, (await db.UserCards
            .AsNoTracking()
            .SingleAsync(card => card.Id == cardId)).Status);
        Assert.Equal(1, await db.Notifications.CountAsync(item =>
            item.Type == NotificationType.CardExpired));
    }

    [Fact]
    public async Task CardExpiryJob_PreservesDashboardSalesAndRemovesExpiredLiability()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        using var factory = new ApiFactory();
        factory.ConfigureTestSettings(timeProvider: clock);
        using HttpClient client = factory.CreateClient();
        Guid pastCard = await AddCardAsync(
            factory,
            clock,
            UserCardStatus.Active,
            10m,
            clock.GetUtcNow().AddMinutes(-1));
        Guid futureCard = await AddCardAsync(
            factory,
            clock,
            UserCardStatus.Active,
            10m,
            clock.GetUtcNow().AddDays(1));

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            List<UserCard> cards = await db.UserCards
                .Include(card => card.Balances)
                .Where(card => card.Id == pastCard || card.Id == futureCard)
                .ToListAsync();
            decimal salesBefore = cards
                .Where(card => AdminDashboardMetricCalculator.IncludesRevenueCard(card.Status))
                .Sum(card => card.PricePaid);
            decimal liabilityBefore = CalculateLiability(cards, clock.GetUtcNow());

            CardExpiryJob job = factory.Services.GetRequiredService<CardExpiryJob>();
            await job.ProcessBatchAsync();

            db.ChangeTracker.Clear();
            cards = await db.UserCards
                .Include(card => card.Balances)
                .Where(card => card.Id == pastCard || card.Id == futureCard)
                .ToListAsync();
            decimal salesAfter = cards
                .Where(card => AdminDashboardMetricCalculator.IncludesRevenueCard(card.Status))
                .Sum(card => card.PricePaid);
            decimal liabilityAfter = CalculateLiability(cards, clock.GetUtcNow());

            Assert.Equal(20m, salesBefore);
            Assert.Equal(salesBefore, salesAfter);
            Assert.Equal(10m, liabilityBefore);
            Assert.Equal(10m, liabilityAfter);
            Assert.Equal(
                UserCardStatus.Expired,
                cards.Single(card => card.Id == pastCard).Status);
        }
    }

    [Fact]
    public async Task GraceWindowAndConcurrentRunsCreateOneSevenDayNotification()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        using var factory = new ApiFactory();
        factory.ConfigureTestSettings(expiryGraceHours: 12, timeProvider: clock);
        using HttpClient client = factory.CreateClient();

        Guid cardId = await AddCardAsync(factory, clock, UserCardStatus.Active, 10m, clock.GetUtcNow().AddDays(7).AddHours(-3));
        ExpiringCardNotificationJob job = factory.Services.GetRequiredService<ExpiringCardNotificationJob>();

        await Task.WhenAll(job.ProcessBatchAsync(), job.ProcessBatchAsync());

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        CardExpiryNotification record = await db.CardExpiryNotifications
            .AsNoTracking()
            .SingleAsync(item => item.CardId == cardId);
        Assert.Equal(7, record.ThresholdDays);
        Assert.Equal(ExpiryNotificationStatus.Sent, record.Status);
        Assert.Equal(1, await db.Notifications.CountAsync(item => item.Type == NotificationType.CardExpiring));
    }

    [Fact]
    public async Task MissedSevenDayNoticeIsSkippedAndOneDayNoticeFiresLater()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        using var factory = new ApiFactory();
        factory.ConfigureTestSettings(expiryGraceHours: 12, timeProvider: clock);
        using HttpClient client = factory.CreateClient();
        Guid cardId = await AddCardAsync(
            factory,
            clock,
            UserCardStatus.Active,
            10m,
            clock.GetUtcNow().AddDays(3),
            activatedAt: clock.GetUtcNow().AddDays(-30));
        ExpiringCardNotificationJob job = factory.Services.GetRequiredService<ExpiringCardNotificationJob>();

        await job.ProcessBatchAsync();

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            CardExpiryNotification skipped = await db.CardExpiryNotifications
                .AsNoTracking()
                .SingleAsync(item => item.CardId == cardId && item.ThresholdDays == 7);
            Assert.Equal(ExpiryNotificationStatus.Skipped, skipped.Status);
            Assert.Empty(await db.Notifications
                .Where(item => item.Type == NotificationType.CardExpiring)
                .ToListAsync());
        }

        clock.Advance(TimeSpan.FromDays(2));
        await job.ProcessBatchAsync();

        using IServiceScope verifyScope = factory.Services.CreateScope();
        AppDbContext verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        List<CardExpiryNotification> records = await verifyDb.CardExpiryNotifications
            .AsNoTracking()
            .Where(item => item.CardId == cardId)
            .ToListAsync();
        Assert.Equal(ExpiryNotificationStatus.Skipped, records.Single(item => item.ThresholdDays == 7).Status);
        Assert.Equal(ExpiryNotificationStatus.Sent, records.Single(item => item.ThresholdDays == 1).Status);
        Assert.Single(await verifyDb.Notifications
            .Where(item => item.Type == NotificationType.CardExpiring)
            .ToListAsync());
    }

    [Fact]
    public async Task ShortValidityCardsGetOnlyTheOneDayNoticeAndInactiveOrEmptyCardsAreSkipped()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        using var factory = new ApiFactory();
        factory.ConfigureTestSettings(expiryGraceHours: 12, timeProvider: clock);
        using HttpClient client = factory.CreateClient();

        Guid shortCard = await AddCardAsync(
            factory,
            clock,
            UserCardStatus.Active,
            5m,
            clock.GetUtcNow().AddHours(12),
            activatedAt: clock.GetUtcNow());
        Guid cancelledCard = await AddCardAsync(
            factory,
            clock,
            UserCardStatus.Cancelled,
            5m,
            clock.GetUtcNow().AddHours(12));
        Guid emptyCard = await AddCardAsync(
            factory,
            clock,
            UserCardStatus.Active,
            0m,
            clock.GetUtcNow().AddHours(12));
        Guid expiredCard = await AddCardAsync(
            factory,
            clock,
            UserCardStatus.Active,
            5m,
            clock.GetUtcNow().AddHours(-1));

        ExpiringCardNotificationJob job = factory.Services.GetRequiredService<ExpiringCardNotificationJob>();
        await job.ProcessBatchAsync();

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        CardExpiryNotification[] shortCardRecords = await db.CardExpiryNotifications
            .AsNoTracking()
            .Where(item => item.CardId == shortCard)
            .ToArrayAsync();
        Assert.Equal(ExpiryNotificationStatus.Skipped, shortCardRecords.Single(item => item.ThresholdDays == 7).Status);
        Assert.Equal(ExpiryNotificationStatus.Sent, shortCardRecords.Single(item => item.ThresholdDays == 1).Status);
        Assert.DoesNotContain(await db.Notifications
            .AsNoTracking()
            .Select(item => item.DataJson)
            .ToListAsync(),
            json => json.Contains(cancelledCard.ToString(), StringComparison.OrdinalIgnoreCase) ||
                json.Contains(emptyCard.ToString(), StringComparison.OrdinalIgnoreCase) ||
                json.Contains(expiredCard.ToString(), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ConfiguredGraceWindowSkipsAThresholdThatWasMissed()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        using var factory = new ApiFactory();
        factory.ConfigureTestSettings(expiryGraceHours: 1, timeProvider: clock);
        using HttpClient client = factory.CreateClient();
        Guid cardId = await AddCardAsync(
            factory,
            clock,
            UserCardStatus.Active,
            10m,
            clock.GetUtcNow().AddDays(7).AddHours(-2));
        ExpiringCardNotificationJob job = factory.Services.GetRequiredService<ExpiringCardNotificationJob>();

        await job.ProcessBatchAsync();

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        CardExpiryNotification record = await db.CardExpiryNotifications
            .AsNoTracking()
            .SingleAsync(item => item.CardId == cardId);
        Assert.Equal(ExpiryNotificationStatus.Skipped, record.Status);
        Assert.Empty(await db.Notifications
            .Where(item => item.Type == NotificationType.CardExpiring)
            .ToListAsync());
    }

    [Fact]
    public async Task RetentionDeletesOnlyReadNotificationsOlderThanConfiguredDays()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        using var factory = new ApiFactory();
        factory.ConfigureTestSettings(readRetentionDays: 30, timeProvider: clock);
        using HttpClient client = factory.CreateClient();
        Guid cardId = await AddCardAsync(
            factory,
            clock,
            UserCardStatus.Active,
            10m,
            clock.GetUtcNow().AddDays(20));

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Guid userId = await db.UserCards
            .Where(item => item.Id == cardId)
            .Select(item => item.UserId)
            .SingleAsync();
        Notification oldRead = NewNotification(userId, clock.GetUtcNow().AddDays(-31), true);
        Notification oldUnread = NewNotification(userId, clock.GetUtcNow().AddDays(-60), false);
        db.Notifications.AddRange(oldRead, oldUnread);
        await db.SaveChangesAsync();
        clock.Advance(TimeSpan.FromDays(31));
        Notification recentRead = NewNotification(userId, clock.GetUtcNow().AddDays(-29), true);
        db.Notifications.Add(recentRead);
        await db.SaveChangesAsync();

        ReadNotificationCleanupService cleanup =
            factory.Services.GetRequiredService<ReadNotificationCleanupService>();
        int deleted = await cleanup.CleanupAsync();

        Assert.Equal(1, deleted);
        Assert.False(await db.Notifications.AsNoTracking().AnyAsync(item => item.Id == oldRead.Id));
        Assert.True(await db.Notifications.AsNoTracking().AnyAsync(item => item.Id == oldUnread.Id));
        Assert.True(await db.Notifications.AsNoTracking().AnyAsync(item => item.Id == recentRead.Id));
    }

    private static async Task<Guid[]> AddExpiredSqlServerCardsAsync(
        SqlServerApiFactory factory,
        int count)
    {
        var cardIds = new List<Guid>();
        for (int index = 0; index < count; index++)
        {
            cardIds.Add(await AddCardAsync(
                factory,
                TimeProvider.System,
                UserCardStatus.Active,
                10m,
                DateTimeOffset.UtcNow.AddMinutes(-5)));
        }

        return cardIds.ToArray();
    }

    private static async Task AssertExpiredExactlyOnceAsync(
        SqlServerApiFactory factory,
        Guid[] cardIds)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        List<UserCard> cards = await db.UserCards.AsNoTracking().ToListAsync();
        Assert.Equal(cardIds.Order(), cards.Select(card => card.Id).Order());
        Assert.All(cards, card => Assert.Equal(UserCardStatus.Expired, card.Status));

        List<Notification> notifications = await db.Notifications
            .AsNoTracking()
            .Where(item => item.Type == NotificationType.CardExpired)
            .ToListAsync();
        Assert.Equal(cardIds.Length, notifications.Count);
        Assert.All(cards, card => Assert.Single(
            notifications,
            item => item.UserId == card.UserId &&
                item.DataJson.Contains(card.Id.ToString(), StringComparison.OrdinalIgnoreCase)));
    }

    private static async Task WaitForBlockedSessionAsync(string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using SqlCommand command = connection.CreateCommand();
        command.CommandText =
            "SELECT COUNT(*) FROM sys.dm_exec_requests " +
            "WHERE database_id = DB_ID() AND blocking_session_id <> 0;";
        for (int attempt = 0; attempt < 200; attempt++)
        {
            if ((int)(await command.ExecuteScalarAsync())! > 0)
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail("The second run never blocked on the first run's uncommitted update.");
    }

    private static async Task<Guid> AddCardAsync(
        WebApplicationFactory<Program> factory,
        TimeProvider clock,
        UserCardStatus status,
        decimal remainingAmount,
        DateTimeOffset? expiresAt,
        DateTimeOffset? activatedAt = null)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AppUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        string email = $"expiry-{Guid.NewGuid():N}@example.com";
        var user = new AppUser { Email = email, UserName = email, EmailConfirmed = true };
        Assert.True((await users.CreateAsync(user, "UserPass1")).Succeeded);

        DateTimeOffset now = clock.GetUtcNow();
        var card = new UserCard
        {
            UserId = user.Id,
            CardPlanId = Guid.CreateVersion7(),
            CardPlanGroupId = Guid.CreateVersion7(),
            PurchasedAt = now.AddDays(-30),
            ActivatedAt = activatedAt ?? now.AddDays(-30),
            ExpiresAt = expiresAt,
            Status = status,
            PricePaid = 10m,
            PlanName = "Expiry test card",
            GroupName = "Expiry tests",
            EntitlementsSnapshot = "[]",
            CreatedAt = now.AddDays(-30)
        };
        db.UserCards.Add(card);
        await db.SaveChangesAsync();
        db.UserCardBalances.Add(new UserCardBalance
        {
            UserCardId = card.Id,
            Kind = CardPlanEntitlementKind.GoodsCredit,
            InitialAmount = 10m,
            RemainingAmount = remainingAmount,
            RowVersion = [1],
            CreatedAt = now.AddDays(-30)
        });
        await db.SaveChangesAsync();
        return card.Id;
    }

    private static decimal CalculateLiability(
        IEnumerable<UserCard> cards,
        DateTimeOffset now)
    {
        var accumulator = new LiabilityMetricAccumulator();
        foreach (UserCard card in cards)
        {
            foreach (UserCardBalance balance in card.Balances)
            {
                accumulator.Add(
                    balance.Kind,
                    balance.CategoryId,
                    balance.CategoryId is null ? "Uncategorized" : "Category",
                    balance.RemainingAmount,
                    card.Status,
                    card.ExpiresAt,
                    now);
            }
        }

        return accumulator.ToTotals().Sum(item => item.RemainingAmount);
    }

    private static Notification NewNotification(Guid userId, DateTimeOffset createdAt, bool isRead)
        => new()
        {
            UserId = userId,
            Type = NotificationType.CardActivated,
            Title = "Retention test",
            TitleAr = "اختبار",
            Body = "Retention",
            BodyAr = "اختبار",
            DataJson = "{}",
            IsRead = isRead,
            ReadAt = isRead ? createdAt : null,
            CreatedAt = createdAt
        };

    private sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan amount) => _now = _now.Add(amount);
    }
}
