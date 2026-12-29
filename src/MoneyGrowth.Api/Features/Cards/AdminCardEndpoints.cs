using System.Data;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.DatabaseCommands;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Pagination;
using MoneyGrowth.Api.Common.Validation;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.AdminDashboard;
using MoneyGrowth.Api.Features.Settlements;
using MoneyGrowth.Api.Features.Notifications;
using MoneyGrowth.Api.Common.Observability;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.Cards;

public sealed class AdminCardEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder admin = app.MapGroup("/api/admin")
            .RequireAuthorization(Policies.AdminOnly)
            .WithTags("Admin Cards");

        admin.MapGet("/cards", async (
            Guid? userId,
            UserCardStatus? status,
            string? plan,
            int? page,
            int? pageSize,
            AppDbContext db,
            CancellationToken ct) =>
        {
            List<UserCard> cards = await db.UserCards
                .AsNoTracking()
                .Include(card => card.Balances)
                .Include(card => card.User)
                .ToListAsync(ct);

            IEnumerable<UserCard> filtered = cards
                .Where(card => userId is null || card.UserId == userId.Value)
                .Where(card => status is null || card.Status == status.Value);

            if (!string.IsNullOrWhiteSpace(plan))
            {
                string term = plan.Trim();
                filtered = filtered.Where(card =>
                    card.PlanName.Contains(term, StringComparison.OrdinalIgnoreCase));
            }

            List<UserCard> sorted = filtered
                .OrderByDescending(card => card.PurchasedAt)
                .ToList();
            (int normalizedPage, int normalizedSize) =
                Paging.Normalize(page, pageSize);
            int totalCount = sorted.Count;
            List<UserCardResponse> items = sorted
                .Skip((normalizedPage - 1) * normalizedSize)
                .Take(normalizedSize)
                .Select(ToCard)
                .ToList();

            return Results.Ok(new PagedResult<UserCardResponse>(
                items,
                normalizedPage,
                normalizedSize,
                totalCount));
        })
            .WithName("SearchAdminCards")
            .WithSummary("Search cards")
            .WithDescription("Filters cards by user, status, plan name, and pagination.")
            .Produces<PagedResult<UserCardResponse>>();

        admin.MapPost("/cards/{id:guid}/activate", async (
            Guid id,
            ICurrentUser currentUser,
            INotificationDeliveryService notificationDelivery,
            MoneyGrowthMetrics metrics,
            AppDbContext db,
            TimeProvider timeProvider,
            CancellationToken ct) =>
        {
            try
            {
                (IResult result, Guid? notificationId) =
                    await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
                    {
                        IQueryable<UserCard> cards = db.UserCards;
                        if (db.Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer")
                        {
                            cards = db.UserCards.FromSqlInterpolated(
                                $"SELECT * FROM [UserCards] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {id}");
                        }

                        UserCard? card = await cards
                            .Include(item => item.Balances)
                            .FirstOrDefaultAsync(item => item.Id == id, ct);
                        if (card is null)
                        {
                            return ((IResult)Results.NotFound(), (Guid?)null);
                        }

                        if (card.Status == UserCardStatus.Active)
                        {
                            await db.Entry(card).Collection(item => item.Balances).LoadAsync(ct);
                            return ((IResult)Results.Ok(ToCard(card)), (Guid?)null);
                        }

                        if (card.Status != UserCardStatus.PendingPayment)
                        {
                            throw new AppException(
                                StatusCodes.Status400BadRequest,
                                "Card cannot be activated",
                                "Only pending-payment cards can be activated.");
                        }

                        SnapshotEntitlement[] entitlements =
                            JsonSerializer.Deserialize<SnapshotEntitlement[]>(
                                card.EntitlementsSnapshot) ?? [];
                        if (entitlements.Length == 0)
                        {
                            throw new AppException(
                                StatusCodes.Status400BadRequest,
                                "Invalid plan",
                                "The plan has no entitlements.");
                        }

                        DateTimeOffset now = timeProvider.GetUtcNow();
                        card.ActivatedAt = now;
                        card.ExpiresAt = card.ValidityDaysSnapshot is { } days
                            ? now.AddDays(days)
                            : null;
                        card.Status = UserCardStatus.Active;

                        for (int index = 0; index < entitlements.Length; index++)
                        {
                            SnapshotEntitlement entitlement = entitlements[index];
                            string idempotencyKey = $"purchase:{card.Id:N}:{index:D3}";
                            if (await db.LedgerEntries.AnyAsync(
                                entry => entry.IdempotencyKey == idempotencyKey,
                                ct))
                            {
                                continue;
                            }

                            var balance = new UserCardBalance
                            {
                                UserCardId = card.Id,
                                Kind = entitlement.Kind,
                                CategoryId = entitlement.CategoryId,
                                ServiceCode = entitlement.ServiceCode,
                                InitialAmount = entitlement.Amount,
                                RemainingAmount = entitlement.Amount,
                                RowVersion = [1]
                            };
                            db.UserCardBalances.Add(balance);

                            await db.SaveChangesAsync(ct);

                            db.LedgerEntries.Add(new LedgerEntry
                            {
                                UserCardBalanceId = balance.Id,
                                Type = LedgerEntryType.Purchase,
                                Amount = entitlement.Amount,
                                BalanceAfter = balance.RemainingAmount,
                                ReferenceType = "UserCard",
                                ReferenceId = card.Id,
                                IdempotencyKey = idempotencyKey,
                                Note = "Initial entitlement at card activation.",
                                CreatedAt = now
                            });
                        }

                        db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                            AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                            "CardActivated",
                            nameof(UserCard),
                            card.Id,
                            new { card.Id, card.UserId }));
                        Notification notification = NotificationFactory.CardActivated(card, now);
                        db.Notifications.Add(notification);
                        await db.SaveChangesAsync(ct);
                        await db.Entry(card).Collection(item => item.Balances).LoadAsync(ct);
                        return ((IResult)Results.Ok(ToCard(card)), (Guid?)notification.Id);
                    }, ct, IsolationLevel.Serializable);

                if (notificationId is not null)
                {
                    metrics.RecordCardActivated();
                    await notificationDelivery.DeliverAsync(notificationId.Value, ct);
                }

                return result;
            }
            catch (Exception exception) when (
                DatabaseExceptionClassifier.IsTransientOrConflict(exception))
            {
                throw MapDatabaseConflict(
                    exception,
                    "card_activation",
                    "Card activation conflicted with another update.");
            }
        })
            .WithName("ActivateAdminCard")
            .WithSummary("Activate a pending-payment card")
            .WithDescription("Creates balances and purchase ledger entries once, then activates the card.")
            .Produces<UserCardResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        admin.MapPost("/cards/{id:guid}/cancel", async (
            Guid id,
            CancelCardRequest request,
            ICurrentUser currentUser,
            INotificationDeliveryService notificationDelivery,
            AppDbContext db,
            TimeProvider timeProvider,
            CancellationToken ct) =>
        {
            (IResult result, Guid? notificationId) =
                await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
                {
                    UserCard? card = await db.UserCards
                        .Include(item => item.Balances)
                        .FirstOrDefaultAsync(item => item.Id == id, ct);
                    if (card is null)
                    {
                        return ((IResult)Results.NotFound(), (Guid?)null);
                    }

                    if (card.Status is not (UserCardStatus.PendingPayment or UserCardStatus.Active))
                    {
                        throw new AppException(
                            StatusCodes.Status400BadRequest,
                            "Card cannot be cancelled",
                            "Only pending-payment or active cards can be cancelled.");
                    }

                    if (card.Status == UserCardStatus.Active)
                    {
                        foreach (UserCardBalance balance in card.Balances)
                        {
                            decimal remaining = balance.RemainingAmount;
                            if (remaining <= 0)
                            {
                                continue;
                            }

                            balance.RemainingAmount = 0m;
                            balance.AdvanceRowVersion();
                            db.LedgerEntries.Add(new LedgerEntry
                            {
                                UserCardBalanceId = balance.Id,
                                Type = LedgerEntryType.Refund,
                                Amount = -remaining,
                                BalanceAfter = 0m,
                                ReferenceType = "UserCard",
                                ReferenceId = card.Id,
                                IdempotencyKey = $"cancel:{card.Id:N}:{balance.Id:N}",
                                Note = request.Reason,
                                CreatedAt = timeProvider.GetUtcNow()
                            });
                        }
                    }

                    card.Status = UserCardStatus.Cancelled;
                    db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                        AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                        "CardCancelled",
                        nameof(UserCard),
                        card.Id,
                        new { card.Id, card.UserId, PreviousStatus = card.ActivatedAt is null ? "PendingPayment" : "Active" }));
                    Notification notification = NotificationFactory.CardCancelled(card, timeProvider.GetUtcNow());
                    db.Notifications.Add(notification);
                    await db.SaveChangesAsync(ct);
                    await db.Entry(card).Collection(item => item.Balances).LoadAsync(ct);
                    return ((IResult)Results.Ok(ToCard(card)), (Guid?)notification.Id);
                }, ct);

            if (notificationId is { } createdNotificationId)
            {
                await notificationDelivery.DeliverAsync(createdNotificationId, ct);
            }

            return result;
        })
            .WithValidation<CancelCardRequest>()
            .WithName("CancelAdminCard")
            .WithSummary("Cancel a pending or active card")
            .WithDescription("Cancels the card and zeroes active balances with refund ledger entries.")
            .Produces<UserCardResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        admin.MapPost("/balances/{id:guid}/adjust", async (
            Guid id,
            AdjustBalanceRequest request,
            ICurrentUser currentUser,
            AppDbContext db,
            TimeProvider timeProvider,
            CancellationToken ct) =>
        {
            try
            {
                return await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
                {
                    UserCardBalance? balance = await db.UserCardBalances
                        .Include(item => item.UserCard)
                        .FirstOrDefaultAsync(item => item.Id == id, ct);
                    if (balance is null)
                    {
                        return Results.NotFound();
                    }

                    if (balance.UserCard.Status != UserCardStatus.Active)
                    {
                        throw new AppException(
                            StatusCodes.Status400BadRequest,
                            "Balance cannot be adjusted",
                            "Only active-card balances can be adjusted.");
                    }

                    decimal resultingAmount = balance.RemainingAmount + request.Amount;
                    if (resultingAmount < 0)
                    {
                        throw new AppException(
                            StatusCodes.Status400BadRequest,
                            "Adjustment rejected",
                            "The balance cannot go below zero.");
                    }

                    balance.RemainingAmount = resultingAmount;
                    balance.AdvanceRowVersion();
                    await db.SaveChangesAsync(ct);

                    db.LedgerEntries.Add(new LedgerEntry
                    {
                        UserCardBalanceId = balance.Id,
                        Type = LedgerEntryType.Adjustment,
                        Amount = request.Amount,
                        BalanceAfter = balance.RemainingAmount,
                        ReferenceType = "UserCardBalance",
                        ReferenceId = balance.Id,
                        IdempotencyKey = null,
                        Note = request.Reason,
                        CreatedAt = timeProvider.GetUtcNow()
                    });
                    db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                        AdminDashboardEndpoints.RequireAdminUserId(currentUser),
                        "BalanceAdjusted",
                        nameof(UserCardBalance),
                        balance.Id,
                        new
                        {
                            BalanceId = balance.Id,
                            balance.UserCardId,
                            request.Amount,
                            balance.RemainingAmount
                        }));
                    await db.SaveChangesAsync(ct);

                    return Results.Ok(new UserCardBalanceResponse(
                        balance.Id,
                        balance.Kind,
                        balance.CategoryId,
                        balance.ServiceCode,
                        balance.InitialAmount,
                        balance.RemainingAmount));
                }, ct);
            }
            catch (Exception exception) when (
                DatabaseExceptionClassifier.IsTransientOrConflict(exception))
            {
                throw MapDatabaseConflict(
                    exception,
                    "balance_adjustment",
                    "Balance adjustment conflicted with another update.");
            }
        })
            .WithValidation<AdjustBalanceRequest>()
            .WithName("AdjustAdminCardBalance")
            .WithSummary("Adjust an active-card balance")
            .WithDescription("Applies a signed adjustment and writes an adjustment ledger entry.")
            .Produces<UserCardBalanceResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
    }

    private static AppException MapDatabaseConflict(
        Exception exception,
        string codePrefix,
        string conflictMessage)
    {
        if (DatabaseExceptionClassifier.IsDeadlock(exception))
        {
            return new ServiceUnavailableException(
                "The database operation is temporarily unavailable. Retry later.",
                $"{codePrefix}_unavailable",
                1);
        }

        return new ConflictException(
            conflictMessage,
            $"{codePrefix}_conflict");
    }

    private static UserCardResponse ToCard(UserCard card)
        => new(
            card.Id,
            card.UserId,
            card.CardPlanId,
            card.CardPlanGroupId,
            card.PurchasedAt,
            card.ActivatedAt,
            card.ExpiresAt,
            card.Status,
            card.PricePaid,
            card.PlanName,
            card.GroupName,
            card.GroupType,
            card.CategoryId,
            card.Balances
                .Select(balance => new UserCardBalanceResponse(
                    balance.Id,
                    balance.Kind,
                    balance.CategoryId,
                    balance.ServiceCode,
                    balance.InitialAmount,
                    balance.RemainingAmount))
                .ToList());

    private sealed record SnapshotEntitlement(
        CardPlanEntitlementKind Kind,
        decimal Amount,
        Guid? CategoryId,
        string? ServiceCode);
}
