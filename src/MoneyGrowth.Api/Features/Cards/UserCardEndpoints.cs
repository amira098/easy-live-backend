using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Pagination;
using MoneyGrowth.Api.Common.Validation;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.Notifications;
using MoneyGrowth.Api.Payments;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.Cards;

public sealed class UserCardEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder cards = app.MapGroup("/api/cards")
            .WithTags("Cards");

        cards.MapPost("/purchase", async (
            PurchaseCardRequest request,
            ICurrentUser currentUser,
            AppDbContext db,
            IPaymentProvider payment,
            INotificationDeliveryService notificationDelivery,
            TimeProvider timeProvider,
            CancellationToken ct) =>
        {
            if (currentUser.UserId is not { } userId)
            {
                throw new AppException(
                    StatusCodes.Status401Unauthorized,
                    "Unauthorized",
                    "Not authenticated.");
            }

            CardPlan? plan = await db.CardPlans
                .Include(item => item.CardPlanGroup)
                .Include(item => item.Entitlements)
                .FirstOrDefaultAsync(item => item.Id == request.CardPlanId, ct);

            if (plan is null ||
                !plan.IsActive ||
                !plan.CardPlanGroup.IsActive)
            {
                throw new AppException(
                    StatusCodes.Status400BadRequest,
                    "Plan unavailable",
                    "The card plan is inactive or unavailable.");
            }

            if (!plan.Entitlements.Any())
            {
                throw new AppException(
                    StatusCodes.Status400BadRequest,
                    "Invalid plan",
                    "The card plan has no entitlements.");
            }

            var card = new UserCard
            {
                UserId = userId,
                CardPlanId = plan.Id,
                CardPlanGroupId = plan.CardPlanGroupId,
                PurchasedAt = timeProvider.GetUtcNow(),
                Status = UserCardStatus.PendingPayment,
                PricePaid = plan.Price,
                PlanName = plan.Name,
                GroupName = plan.CardPlanGroup.Name,
                GroupType = plan.CardPlanGroup.Type,
                CategoryId = plan.CardPlanGroup.CategoryId,
                ValidityDaysSnapshot = plan.ValidityDays,
                EntitlementsSnapshot = JsonSerializer.Serialize(
                    plan.Entitlements.Select(entitlement => new SnapshotEntitlement(
                        entitlement.Kind,
                        entitlement.Amount,
                        entitlement.CategoryId,
                        entitlement.ServiceCode)).ToList())
            };

            db.UserCards.Add(card);
            await db.SaveChangesAsync(ct);

            PaymentResult paymentResult = await payment.StartPurchaseAsync(
                card.Id,
                card.PricePaid,
                ct);
            if (!paymentResult.Accepted)
            {
                Guid notificationId = await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
                {
                    UserCard? rejectedCard = await db.UserCards
                        .FirstOrDefaultAsync(item => item.Id == card.Id, ct);
                    if (rejectedCard is null)
                    {
                        throw new InvalidOperationException(
                            "The pending-payment card disappeared before payment rejection was recorded.");
                    }

                    rejectedCard.Status = UserCardStatus.Cancelled;
                    Notification notification = NotificationFactory.CardCancelled(
                        rejectedCard,
                        timeProvider.GetUtcNow());
                    db.Notifications.Add(notification);
                    await db.SaveChangesAsync(ct);
                    return notification.Id;
                }, ct);
                await notificationDelivery.DeliverAsync(notificationId, ct);
                throw new AppException(
                    StatusCodes.Status400BadRequest,
                    "Payment rejected",
                    paymentResult.Message ?? "The payment provider rejected the purchase.");
            }

            await db.Entry(card).Collection(item => item.Balances).LoadAsync(ct);
            return Results.Created($"/api/cards/{card.Id}", ToCard(card));
        })
            .WithValidation<PurchaseCardRequest>()
            .WithName("PurchaseCard")
            .WithSummary("Purchase an active card plan")
            .WithDescription("Creates a PendingPayment card and snapshots the plan entitlements and price.")
            .Produces<UserCardResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        cards.MapGet("/my", async (
            ICurrentUser currentUser,
            AppDbContext db,
            CancellationToken ct) =>
        {
            if (currentUser.UserId is not { } userId)
            {
                throw new AppException(
                    StatusCodes.Status401Unauthorized,
                    "Unauthorized",
                    "Not authenticated.");
            }

            List<UserCard> ownedCards = await db.UserCards
                .AsNoTracking()
                .Include(card => card.Balances)
                .Where(card => card.UserId == userId)
                .OrderByDescending(card => card.PurchasedAt)
                .ThenByDescending(card => card.Id)
                .ToListAsync(ct);

            return Results.Ok(ownedCards.Select(ToCard).ToList());
        })
            .WithName("GetMyCards")
            .WithSummary("List the authenticated user's cards")
            .WithDescription("Returns owned cards and balances ordered by purchase time.")
            .Produces<IReadOnlyList<UserCardResponse>>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        app.MapGet("/api/wallet/summary", async (
            ICurrentUser currentUser,
            AppDbContext db,
            TimeProvider timeProvider,
            CancellationToken ct) =>
        {
            if (currentUser.UserId is not { } userId)
            {
                throw new AppException(
                    StatusCodes.Status401Unauthorized,
                    "Unauthorized",
                    "Not authenticated.");
            }

            DateTimeOffset now = timeProvider.GetUtcNow();
            List<UserCard> cards = await db.UserCards
                .AsNoTracking()
                .Include(card => card.Balances)
                .Where(card =>
                    card.UserId == userId &&
                    card.Status == UserCardStatus.Active &&
                    (card.ExpiresAt == null || card.ExpiresAt > now))
                .ToListAsync(ct);

            List<WalletCardBalanceBreakdown> goodsCards = GetCardBreakdown(
                cards,
                CardPlanEntitlementKind.GoodsCredit);
            List<WalletCardBalanceBreakdown> serviceCards = GetCardBreakdown(
                cards,
                CardPlanEntitlementKind.ServiceCredit);
            List<ServiceUnitsBalanceResponse> serviceUnits = cards
                .SelectMany(card => card.Balances
                    .Where(balance => balance.Kind == CardPlanEntitlementKind.ServiceUnits)
                    .Select(balance => new
                    {
                        Card = card,
                        Balance = balance
                    }))
                .GroupBy(item => new
                {
                    item.Balance.CategoryId,
                    ServiceCode = item.Balance.ServiceCode?.ToUpperInvariant()
                })
                .Select(group =>
                {
                    List<WalletCardBalanceBreakdown> breakdown = group
                        .GroupBy(item => item.Card.Id)
                        .Select(cardGroup =>
                        {
                            UserCard card = cardGroup.First().Card;
                            return new WalletCardBalanceBreakdown(
                                card.Id,
                                card.PlanName,
                                card.GroupType,
                                card.ExpiresAt,
                                cardGroup.Sum(item => item.Balance.RemainingAmount));
                        })
                        .OrderBy(item => item.ExpiresAt)
                        .ThenBy(item => item.CardId)
                        .ToList();
                    return new ServiceUnitsBalanceResponse(
                        group.Key.CategoryId,
                        group.First().Balance.ServiceCode,
                        group.Sum(item => item.Balance.RemainingAmount),
                        breakdown.Where(item => item.RemainingAmount > 0m)
                            .Select(item => item.ExpiresAt)
                            .Where(expiry => expiry.HasValue)
                            .Min(),
                        breakdown);
                })
                .OrderBy(item => item.CategoryId)
                .ThenBy(item => item.ServiceCode)
                .ToList();

            return Results.Ok(new WalletSummaryResponse(
                goodsCards.Sum(item => item.RemainingAmount),
                GetNextExpiry(goodsCards),
                goodsCards,
                serviceCards.Sum(item => item.RemainingAmount),
                GetNextExpiry(serviceCards),
                serviceCards,
                serviceUnits));
        })
            .WithTags("Wallet")
            .WithName("GetMyWalletSummary")
            .WithSummary("Get the authenticated user's wallet balances")
            .WithDescription("Returns eligible goods and service credit separately, with service units grouped by service code and category.")
            .Produces<WalletSummaryResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        app.MapGet("/api/wallet/transactions", async (
            ICurrentUser currentUser,
            Guid? cardId,
            DateTimeOffset? from,
            DateTimeOffset? to,
            int? page,
            int? pageSize,
            AppDbContext db,
            CancellationToken ct) =>
        {
            if (currentUser.UserId is not { } userId)
            {
                throw new AppException(
                    StatusCodes.Status401Unauthorized,
                    "Unauthorized",
                    "Not authenticated.");
            }

            IQueryable<LedgerEntry> query = db.LedgerEntries
                .AsNoTracking()
                .Where(entry => entry.UserCardBalance.UserCard.UserId == userId);
            if (cardId is { } id)
            {
                query = query.Where(entry => entry.UserCardBalance.UserCardId == id);
            }

            if (from is { } earliest)
            {
                query = query.Where(entry => entry.CreatedAt >= earliest);
            }

            if (to is { } latest)
            {
                query = query.Where(entry => entry.CreatedAt <= latest);
            }

            (int normalizedPage, int normalizedSize) = Paging.Normalize(page, pageSize);
            int totalCount = await query.CountAsync(ct);
            // Sorts only the indexed columns, and then reads the full rows of this page alone.
            IQueryable<Guid> pageIds = query
                .OrderByDescending(entry => entry.CreatedAt)
                .ThenByDescending(entry => entry.Id)
                .Select(entry => entry.Id)
                .Skip(Paging.Offset(normalizedPage, normalizedSize))
                .Take(normalizedSize);
            List<LedgerEntry> entries = await db.LedgerEntries
                .AsNoTracking()
                .Where(entry => pageIds.Contains(entry.Id))
                .OrderByDescending(entry => entry.CreatedAt)
                .ThenByDescending(entry => entry.Id)
                .ToListAsync(ct);
            return Results.Ok(new PagedResult<LedgerEntryResponse>(
                entries.Select(ToLedger).ToList(),
                normalizedPage,
                normalizedSize,
                totalCount));
        })
            .WithTags("Wallet")
            .WithName("GetMyWalletTransactions")
            .WithSummary("List wallet ledger transactions")
            .WithDescription("Returns the authenticated user's ledger entries, optionally filtered by card and time.")
            .Produces<PagedResult<LedgerEntryResponse>>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);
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
                .OrderBy(balance => balance.Id)
                .Select(balance => new UserCardBalanceResponse(
                    balance.Id,
                    balance.Kind,
                    balance.CategoryId,
                    balance.ServiceCode,
                    balance.InitialAmount,
                    balance.RemainingAmount))
                .ToList());

    private static List<WalletCardBalanceBreakdown> GetCardBreakdown(
        IEnumerable<UserCard> cards,
        CardPlanEntitlementKind kind)
        => cards
            .SelectMany(card => card.Balances
                .Where(balance => balance.Kind == kind)
                .Select(balance => new { Card = card, Balance = balance }))
            .GroupBy(item => item.Card.Id)
            .Select(group =>
            {
                UserCard card = group.First().Card;
                return new WalletCardBalanceBreakdown(
                    card.Id,
                    card.PlanName,
                    card.GroupType,
                    card.ExpiresAt,
                    group.Sum(item => item.Balance.RemainingAmount));
            })
            .OrderBy(item => item.ExpiresAt)
            .ThenBy(item => item.CardId)
            .ToList();

    private static DateTimeOffset? GetNextExpiry(
        IEnumerable<WalletCardBalanceBreakdown> balances)
        => balances
            .Where(balance => balance.RemainingAmount > 0m)
            .Select(balance => balance.ExpiresAt)
            .Where(expiry => expiry.HasValue)
            .Min();

    private static LedgerEntryResponse ToLedger(LedgerEntry entry)
        => new(
            entry.Id,
            entry.UserCardBalanceId,
            entry.Type,
            entry.Amount,
            entry.BalanceAfter,
            entry.ReferenceType,
            entry.ReferenceId,
            entry.IdempotencyKey,
            entry.Note,
            entry.CreatedAt);

    private sealed record SnapshotEntitlement(
        CardPlanEntitlementKind Kind,
        decimal Amount,
        Guid? CategoryId,
        string? ServiceCode);
}
