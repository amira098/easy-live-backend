using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Common.DatabaseCommands;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Observability;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.Notifications;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.Redemptions;

public sealed class RedemptionService(
    AppDbContext db,
    TimeProvider timeProvider,
    MoneyGrowthMetrics metrics,
    INotificationDeliveryService notificationDelivery) : IRedemptionService
{
    private const int TokenLifetimeSeconds = 90;
    private const int MaximumFailedAttempts = 5;
    private const int MaximumConcurrencyAttempts = 3;
    private const string CardExpiredTitle = "Card expired";
    private const string CardExpiredCode = "CardExpired";
    private const string ActiveCardRequiredCode = "ActiveCardRequired";

    public async Task<CreateRedemptionTokenResponse> CreateTokenAsync(Guid userId, CancellationToken ct)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        string tokenValue = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        Guid tokenId = Guid.CreateVersion7();
        string tokenHash = HashToken(tokenValue);
        DateTimeOffset expiresAt = now.AddSeconds(TokenLifetimeSeconds);
        await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
        {
            RedemptionToken? alreadyCreated = await db.RedemptionTokens
                .FirstOrDefaultAsync(existing => existing.Id == tokenId, ct);
            if (alreadyCreated is not null)
            {
                return;
            }

            bool hasActiveCard = (await db.UserCards
                    .AsNoTracking()
                    .Where(card => card.UserId == userId && card.Status == UserCardStatus.Active)
                    .Select(card => new { card.ExpiresAt })
                    .ToListAsync(ct))
                .Any(card => card.ExpiresAt is null || card.ExpiresAt > now);
            if (!hasActiveCard)
            {
                throw new AppException(
                    StatusCodes.Status400BadRequest,
                    "Active card required",
                    "An active, unexpired card is required to create a redemption QR token.",
                    await GetNoUsableCardCodeAsync(userId, ct));
            }

            var token = new RedemptionToken
            {
                Id = tokenId,
                UserId = userId,
                TokenHash = tokenHash,
                ExpiresAt = expiresAt,
                Status = RedemptionTokenStatus.Active
            };
            List<RedemptionToken> previousTokens = await db.RedemptionTokens
                .Where(existing =>
                    existing.UserId == userId &&
                    existing.Status == RedemptionTokenStatus.Active)
                .ToListAsync(ct);
            foreach (RedemptionToken previous in previousTokens)
            {
                previous.Status = RedemptionTokenStatus.Cancelled;
                previous.AdvanceRowVersion();
            }

            db.RedemptionTokens.Add(token);
            await db.SaveChangesAsync(ct);
        }, ct, IsolationLevel.Serializable);

        metrics.RecordQrTokenCreated();
        return new CreateRedemptionTokenResponse(tokenId, tokenValue, expiresAt);
    }

    public async Task<RedemptionTokenStatusResponse> GetTokenStatusAsync(
        Guid userId,
        Guid tokenId,
        CancellationToken ct)
    {
        RedemptionToken? token = await db.RedemptionTokens
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.Id == tokenId && item.UserId == userId,
                ct);
        if (token is null)
        {
            throw new NotFoundException("The QR token was not found.");
        }

        RedemptionTokenStatus status = token.Status == RedemptionTokenStatus.Active &&
            token.ExpiresAt <= timeProvider.GetUtcNow()
                ? RedemptionTokenStatus.Expired
                : token.Status;
        return new RedemptionTokenStatusResponse(status);
    }

    public async Task<RedemptionScanResponse> ScanAsync(
        Guid cashierUserId,
        RedemptionTokenRequest request,
        CancellationToken ct)
    {
        CashierContext cashier = await GetCashierContextAsync(cashierUserId, ct);
        RedemptionToken token = await GetUsableTokenAsync(request.Token, ct);
        List<UserCardBalance> balances = await LoadBalancesAsync(token.UserId, tracking: false, ct);
        DateTimeOffset now = timeProvider.GetUtcNow();
        IReadOnlyList<ScannableBalanceResponse> usableBalances = balances
            .Where(balance => IsUsableAtProvider(balance, cashier.Provider.CategoryId, now))
            .OrderBy(balance => balance.UserCard.ExpiresAt is null)
            .ThenBy(balance => balance.UserCard.ExpiresAt)
            .ThenBy(balance => balance.CreatedAt)
            .Select(balance => new ScannableBalanceResponse(
                balance.Id,
                balance.UserCardId,
                balance.Kind,
                balance.CategoryId,
                balance.ServiceCode,
                balance.RemainingAmount,
                balance.UserCard.ExpiresAt))
            .ToList();

        AppUser? user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == token.UserId, ct);
        return new RedemptionScanResponse(
            token.Id,
            user?.DisplayName ?? "Customer",
            usableBalances);
    }

    public async Task<RedemptionQuoteResponse> QuoteAsync(
        Guid cashierUserId,
        RedemptionQuoteRequest request,
        CancellationToken ct)
    {
        CashierContext cashier = await GetCashierContextAsync(cashierUserId, ct);
        RedemptionToken token = await GetUsableTokenAsync(request.Token, ct);
        RedemptionPlanningResult planning = await CreatePlanAsync(
            token.UserId,
            cashier.Provider,
            request.Items,
            tracking: false,
            ct);
        RedemptionAllocationPlan plan = planning.Plan;
        if (!plan.IsFullyCovered)
        {
            ThrowNotCovered(isConfirm: false, planning.IsRejectedOnlyByCardExpiry);
        }

        return ToQuoteResponse(plan);
    }

    public async Task<RedemptionResponse> ConfirmAsync(
        Guid cashierUserId,
        ConfirmRedemptionRequest request,
        CancellationToken ct)
    {
        string tokenHash = HashToken(request.Token);

        for (int attempt = 0; attempt < MaximumConcurrencyAttempts; attempt++)
        {
            try
            {
                (RedemptionResponse response, Guid? createdNotificationId) =
                    await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
                {
                    CashierContext cashier = await GetCashierContextAsync(cashierUserId, ct);

                    // Calls with the same key run one at a time, so a retry waits for the call in flight and then
                    // finds its committed redemption instead of a used QR token.
                    await SqlServerApplicationLock.AcquireAsync(
                        db,
                        GetConfirmLockResource(cashier.Branch.Id, request.IdempotencyKey),
                        ConfirmationUnavailableException,
                        ct);
                    Redemption? existing = await FindByIdempotencyKeyAsync(
                        cashier.Branch.Id,
                        request.IdempotencyKey,
                        ct);
                    if (existing is not null)
                    {
                        return (await ToReplayResponseAsync(existing, request, ct), (Guid?)null);
                    }

                    RedemptionToken token = await GetUsableTokenAsync(request.Token, ct, tracking: true);
                    DateTimeOffset now = timeProvider.GetUtcNow();
                    RedemptionPlanningResult planning = await CreatePlanAsync(
                        token.UserId,
                        cashier.Provider,
                        request.Items,
                        tracking: true,
                        ct,
                        isConfirm: true);
                    RedemptionAllocationPlan plan = planning.Plan;
                    if (!plan.IsFullyCovered)
                    {
                        ThrowNotCovered(isConfirm: true, planning.IsRejectedOnlyByCardExpiry);
                    }

                    var redemption = new Redemption
                    {
                        UserId = token.UserId,
                        BranchId = cashier.Branch.Id,
                        ProviderId = cashier.Provider.Id,
                        CashierUserId = cashierUserId,
                        RedemptionTokenId = token.Id,
                        TotalAmount = plan.TotalAmount,
                        Status = RedemptionStatus.Completed,
                        IdempotencyKey = request.IdempotencyKey,
                        CreatedAt = now
                    };
                    Dictionary<Guid, UserCardBalance> balancesById =
                        planning.Balances.ToDictionary(balance => balance.Id);
                    var ledgerIndex = 0;
                    foreach (PlannedRedemptionLine plannedLine in plan.Lines)
                    {
                        var line = new RedemptionLine
                        {
                            RedemptionId = redemption.Id,
                            CatalogItemId = plannedLine.Item.Id,
                            Type = plannedLine.Item.Type,
                            ItemNameSnapshot = plannedLine.Item.Name,
                            Quantity = plannedLine.Quantity,
                            UnitPriceSnapshot = plannedLine.Item.Price,
                            LineTotal = plannedLine.LineTotal
                        };

                        foreach (PlannedBalanceAllocation plannedAllocation in plannedLine.Allocations)
                        {
                            UserCardBalance balance = balancesById[plannedAllocation.BalanceId];
                            balance.RemainingAmount -= plannedAllocation.AmountOrUnitsDeducted;
                            balance.AdvanceRowVersion();
                            var allocation = new RedemptionLineAllocation
                            {
                                RedemptionLineId = line.Id,
                                UserCardBalanceId = balance.Id,
                                UserCardBalance = balance,
                                AmountOrUnitsDeducted = plannedAllocation.AmountOrUnitsDeducted
                            };
                            line.Allocations.Add(allocation);
                            db.LedgerEntries.Add(new LedgerEntry
                            {
                                UserCardBalanceId = balance.Id,
                                Type = LedgerEntryType.Redemption,
                                Amount = -plannedAllocation.AmountOrUnitsDeducted,
                                BalanceAfter = balance.RemainingAmount,
                                ReferenceType = "Redemption",
                                ReferenceId = redemption.Id,
                                IdempotencyKey = $"redemption:{redemption.Id:N}:{ledgerIndex++:D4}",
                                Note = "Catalog redemption.",
                                CreatedAt = now
                            });
                        }

                        redemption.Lines.Add(line);
                    }

                    token.Status = RedemptionTokenStatus.Used;
                    token.UsedAt = now;
                    token.AdvanceRowVersion();
                    db.Redemptions.Add(redemption);
                    Notification notification = NotificationFactory.RedemptionCompleted(
                        redemption.UserId,
                        redemption.TotalAmount,
                        cashier.Provider.Name,
                        redemption.Id,
                        now);
                    db.Notifications.Add(notification);
                    await db.SaveChangesAsync(ct);
                    return (ToRedemptionResponse(redemption), (Guid?)notification.Id);
                }, ct);

                if (createdNotificationId is { } createdId)
                {
                    metrics.RecordRedemptionCompleted();
                    await notificationDelivery.DeliverAsync(createdId, ct);
                }

                return response;
            }
            catch (RedemptionBusinessException exception)
            {
                db.ChangeTracker.Clear();
                if (await FindCommittedReplayAsync(cashierUserId, request, ct) is { } replay)
                {
                    return replay;
                }

                metrics.RecordRedemptionFailed(GetFailureReason(exception.Title, exception.Message));
                bool locked = await RecordFailedAttemptAsync(tokenHash, ct);
                if (locked)
                {
                    metrics.RecordQrTokenLocked();
                    metrics.RecordRedemptionFailed("token_locked");
                    throw TokenLockedException();
                }

                throw new AppException(exception.StatusCode, exception.Title, exception.Message, exception.Code);
            }
            catch (ServiceUnavailableException)
            {
                // The lock was not granted in time: a call with the same key is still running, or has just finished.
                metrics.RecordConcurrencyConflict();
                db.ChangeTracker.Clear();
                if (await FindCommittedReplayAsync(cashierUserId, request, ct) is { } replay)
                {
                    return replay;
                }

                if (attempt + 1 == MaximumConcurrencyAttempts)
                {
                    metrics.RecordRedemptionFailed("concurrency_conflict");
                    throw;
                }
            }
            catch (AppException exception)
            {
                // A conflict without a code is a used or cancelled QR token, possibly used by a call with this same key.
                if (exception is ConflictException { Code: null })
                {
                    db.ChangeTracker.Clear();
                    if (await FindCommittedReplayAsync(cashierUserId, request, ct) is { } replay)
                    {
                        return replay;
                    }
                }

                metrics.RecordRedemptionFailed(GetFailureReason(exception.Title, exception.Message));
                throw;
            }
            catch (DbUpdateConcurrencyException)
            {
                metrics.RecordConcurrencyConflict();
                db.ChangeTracker.Clear();
                if (attempt + 1 == MaximumConcurrencyAttempts)
                {
                    if (await FindCommittedReplayAsync(cashierUserId, request, ct) is { } replay)
                    {
                        return replay;
                    }

                    metrics.RecordRedemptionFailed("concurrency_conflict");
                    throw new ConflictException(
                        "The redemption conflicted with another update. Please scan a new QR token and try again.");
                }

                await Task.Delay(TimeSpan.FromMilliseconds(20 * (attempt + 1)), ct);
            }
            catch (DbUpdateException exception) when (
                DatabaseExceptionClassifier.IsTransientOrConflict(exception))
            {
                metrics.RecordConcurrencyConflict();
                db.ChangeTracker.Clear();
                if (attempt + 1 == MaximumConcurrencyAttempts)
                {
                    if (await FindCommittedReplayAsync(cashierUserId, request, ct) is { } replay)
                    {
                        return replay;
                    }

                    metrics.RecordRedemptionFailed("concurrency_conflict");
                    if (DatabaseExceptionClassifier.IsDeadlock(exception))
                    {
                        throw ConfirmationUnavailableException();
                    }

                    throw new ConflictException(
                        "The redemption conflicted with another update. Please scan a new QR token and try again.",
                        "redemption_confirmation_conflict");
                }

                await Task.Delay(TimeSpan.FromMilliseconds(20 * (attempt + 1)), ct);
            }
            catch (DbException exception) when (
                DatabaseExceptionClassifier.IsTransientOrConflict(exception))
            {
                metrics.RecordConcurrencyConflict();
                db.ChangeTracker.Clear();
                if (attempt + 1 == MaximumConcurrencyAttempts)
                {
                    if (await FindCommittedReplayAsync(cashierUserId, request, ct) is { } replay)
                    {
                        return replay;
                    }

                    metrics.RecordRedemptionFailed("concurrency_conflict");
                    if (DatabaseExceptionClassifier.IsDeadlock(exception))
                    {
                        throw ConfirmationUnavailableException();
                    }

                    throw new ConflictException(
                        "The redemption conflicted with another update. Please scan a new QR token and try again.",
                        "redemption_confirmation_conflict");
                }

                await Task.Delay(TimeSpan.FromMilliseconds(20 * (attempt + 1)), ct);
            }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                if (await FindCommittedReplayAsync(cashierUserId, request, ct) is { } replay)
                {
                    return replay;
                }

                throw;
            }
        }

        throw new ConflictException(
            "The redemption conflicted with another update. Please scan a new QR token and try again.");
    }

    /// <summary>
    /// Explains why a customer has no usable card. Call it only after finding no unexpired <c>Active</c> card, so a
    /// card that is still <c>Active</c> here has passed its expiry and is waiting for the expiry job.
    /// </summary>
    private async Task<string> GetNoUsableCardCodeAsync(Guid userId, CancellationToken ct)
    {
        List<UserCardStatus> statuses = await db.UserCards
            .AsNoTracking()
            .Where(card => card.UserId == userId)
            .Select(card => card.Status)
            .Distinct()
            .ToListAsync(ct);
        return statuses.Count > 0 &&
            statuses.All(status => status is UserCardStatus.Active or UserCardStatus.Expired)
                ? CardExpiredCode
                : ActiveCardRequiredCode;
    }

    private static string GetFailureReason(string title, string message)
        => title switch
        {
            "Insufficient balance" or CardExpiredTitle => "insufficient_balance",
            "QR token locked" => "token_locked",
            "QR token expired" => "invalid_token",
            "Provider mismatch" => "provider_mismatch",
            _ when message.Contains("QR token", StringComparison.OrdinalIgnoreCase) => "invalid_token",
            _ => "other"
        };

    private async Task<RedemptionPlanningResult> CreatePlanAsync(
        Guid userId,
        Provider provider,
        IReadOnlyList<RedemptionItemRequest> requestedItems,
        bool tracking,
        CancellationToken ct,
        bool isConfirm = false)
    {
        Guid[] itemIds = requestedItems.Select(item => item.CatalogItemId).Distinct().ToArray();
        IQueryable<CatalogItem> query = db.CatalogItems.Where(item => itemIds.Contains(item.Id));
        if (!tracking)
        {
            query = query.AsNoTracking();
        }

        List<CatalogItem> catalogItems = await query.ToListAsync(ct);
        if (catalogItems.Count != itemIds.Length)
        {
            ThrowBusinessFailure(
                isConfirm,
                StatusCodes.Status400BadRequest,
                "Invalid catalog item",
                "One or more requested catalog items do not exist.");
        }

        if (catalogItems.Any(item => item.ProviderId != provider.Id))
        {
            ThrowBusinessFailure(
                isConfirm,
                StatusCodes.Status403Forbidden,
                "Forbidden",
                "All requested catalog items must belong to the cashier's provider.");
        }

        if (catalogItems.Any(item => !item.IsActive))
        {
            ThrowBusinessFailure(
                isConfirm,
                StatusCodes.Status400BadRequest,
                "Inactive catalog item",
                "One or more requested catalog items are inactive.");
        }

        List<UserCardBalance> balances = await LoadBalancesAsync(userId, tracking, ct);
        DateTimeOffset now = timeProvider.GetUtcNow();
        Dictionary<Guid, RedemptionCatalogItem> itemsById = catalogItems.ToDictionary(
            item => item.Id,
            item => new RedemptionCatalogItem(
                item.Id,
                item.Type,
                item.Name,
                item.Price,
                item.ServiceCode));
        RedemptionAvailableBalance[] availableBalances = balances
            .Select(balance => new RedemptionAvailableBalance(
                balance.Id,
                balance.UserCardId,
                balance.Kind,
                balance.CategoryId,
                balance.ServiceCode,
                balance.RemainingAmount,
                balance.CreatedAt,
                balance.UserCard.ExpiresAt,
                balance.UserCard.Status))
            .ToArray();

        RedemptionAllocationPlan plan = RedemptionAllocationPlanner.Create(
            requestedItems,
            itemsById,
            availableBalances,
            provider.CategoryId,
            now);
        bool isRejectedOnlyByCardExpiry = RedemptionAllocationPlanner.IsRejectedOnlyByCardExpiry(
            plan,
            requestedItems,
            itemsById,
            availableBalances,
            provider.CategoryId,
            now);
        return new RedemptionPlanningResult(plan, balances, isRejectedOnlyByCardExpiry);
    }

    private async Task<List<UserCardBalance>> LoadBalancesAsync(
        Guid userId,
        bool tracking,
        CancellationToken ct)
    {
        IQueryable<UserCardBalance> query = db.UserCardBalances
            .Include(balance => balance.UserCard)
            .Where(balance => balance.UserCard.UserId == userId);
        if (!tracking)
        {
            query = query.AsNoTracking();
        }

        return await query.ToListAsync(ct);
    }

    private async Task<RedemptionToken> GetUsableTokenAsync(
        string tokenValue,
        CancellationToken ct,
        bool tracking = false)
    {
        string tokenHash = HashToken(tokenValue);
        IQueryable<RedemptionToken> query = db.RedemptionTokens;
        if (!tracking)
        {
            query = query.AsNoTracking();
        }

        RedemptionToken? token = await query.FirstOrDefaultAsync(
            item => item.TokenHash == tokenHash,
            ct);
        if (token is null)
        {
            throw new NotFoundException("The QR token is invalid or unavailable.");
        }

        EnsureTokenUsable(token);
        return token;
    }

    private void EnsureTokenUsable(RedemptionToken token)
    {
        if (token.FailedAttempts >= MaximumFailedAttempts)
        {
            throw TokenLockedException();
        }

        if (token.Status == RedemptionTokenStatus.Active &&
            token.ExpiresAt <= timeProvider.GetUtcNow())
        {
            throw new AppException(
                StatusCodes.Status400BadRequest,
                "QR token expired",
                "The QR token has expired. Ask the customer to create a new QR token.");
        }

        if (token.Status == RedemptionTokenStatus.Used)
        {
            throw new ConflictException("The QR token has already been used.");
        }

        if (token.Status == RedemptionTokenStatus.Expired)
        {
            throw new AppException(
                StatusCodes.Status400BadRequest,
                "QR token expired",
                "The QR token has expired. Ask the customer to create a new QR token.");
        }

        if (token.Status == RedemptionTokenStatus.Cancelled)
        {
            throw new ConflictException("The QR token was cancelled or replaced.");
        }
    }

    private async Task<CashierContext> GetCashierContextAsync(Guid cashierUserId, CancellationToken ct)
    {
        List<StaffMember> memberships = await db.StaffMembers
            .Include(member => member.Branch)
                .ThenInclude(branch => branch.Provider)
            .Where(member => member.UserId == cashierUserId && member.IsActive)
            .ToListAsync(ct);
        if (memberships.Count != 1)
        {
            throw new ForbiddenException(
                "The cashier must have exactly one active branch assignment to use redemption endpoints.");
        }

        StaffMember membership = memberships[0];
        if (membership.Role is not (StaffRole.Cashier or StaffRole.Manager) ||
            !membership.Branch.IsActive ||
            !membership.Branch.Provider.IsActive)
        {
            throw new ForbiddenException(
                "The cashier, branch, and provider must all be active.");
        }

        return new CashierContext(membership.Branch, membership.Branch.Provider);
    }

    /// <summary>
    /// After a failed confirm, returns the original result if another call with the same key has committed.
    /// </summary>
    private async Task<RedemptionResponse?> FindCommittedReplayAsync(
        Guid cashierUserId,
        ConfirmRedemptionRequest request,
        CancellationToken ct)
    {
        CashierContext cashier = await GetCashierContextAsync(cashierUserId, ct);
        Redemption? existing = await FindByIdempotencyKeyAsync(cashier.Branch.Id, request.IdempotencyKey, ct);
        return existing is null ? null : await ToReplayResponseAsync(existing, request, ct);
    }

    /// <summary>
    /// Returns the original result, but only to a retry of the identical request. Every path that finds a redemption
    /// by its idempotency key must go through here, so a reused key never returns another customer's redemption.
    /// </summary>
    private async Task<RedemptionResponse> ToReplayResponseAsync(
        Redemption existing,
        ConfirmRedemptionRequest request,
        CancellationToken ct)
    {
        if (!await IsSameQrTokenAsync(existing, request.Token, ct) || !IsSameBasket(existing, request.Items))
        {
            throw new ConflictException(
                "The idempotency key was already used for a redemption with a different QR token or different items.",
                "redemption_confirmation_conflict");
        }

        return ToRedemptionResponse(existing);
    }

    private async Task<bool> IsSameQrTokenAsync(Redemption existing, string tokenValue, CancellationToken ct)
    {
        string tokenHash = HashToken(tokenValue);
        if (existing.RedemptionToken is { } usedToken)
        {
            return usedToken.TokenHash == tokenHash;
        }

        // Redemptions older than the link only prove the customer, so accept any used QR token of that customer.
        return await db.RedemptionTokens.AsNoTracking().AnyAsync(
            token =>
                token.TokenHash == tokenHash &&
                token.UserId == existing.UserId &&
                token.Status == RedemptionTokenStatus.Used,
            ct);
    }

    private static bool IsSameBasket(Redemption existing, IReadOnlyList<RedemptionItemRequest> requestedItems)
    {
        Dictionary<Guid, int> originalBasket = existing.Lines
            .GroupBy(line => line.CatalogItemId)
            .ToDictionary(group => group.Key, group => group.Sum(line => line.Quantity));
        Dictionary<Guid, int> requestedBasket = requestedItems
            .GroupBy(item => item.CatalogItemId)
            .ToDictionary(group => group.Key, group => group.Sum(item => item.Quantity));
        return originalBasket.Count == requestedBasket.Count &&
            originalBasket.All(item =>
                requestedBasket.TryGetValue(item.Key, out int quantity) && quantity == item.Value);
    }

    // The key is hashed because it can be longer than a lock resource name allows.
    private static string GetConfirmLockResource(Guid branchId, string idempotencyKey)
        => $"redemption-confirm:{branchId:D}:{HashToken(idempotencyKey)}";

    private static ServiceUnavailableException ConfirmationUnavailableException()
        => new(
            "Redemption confirmation is temporarily unavailable. Retry later.",
            "redemption_confirmation_unavailable",
            1);

    private async Task<Redemption?> FindByIdempotencyKeyAsync(
        Guid branchId,
        string idempotencyKey,
        CancellationToken ct)
        => await db.Redemptions
            .AsNoTracking()
            .Include(redemption => redemption.RedemptionToken)
            .Include(redemption => redemption.Lines)
                .ThenInclude(line => line.Allocations)
                    .ThenInclude(allocation => allocation.UserCardBalance)
            .FirstOrDefaultAsync(
                redemption =>
                    redemption.BranchId == branchId &&
                    redemption.IdempotencyKey == idempotencyKey,
                ct);

    private async Task<bool> RecordFailedAttemptAsync(string tokenHash, CancellationToken ct)
    {
        RedemptionToken? token = await db.RedemptionTokens
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.TokenHash == tokenHash, ct);
        if (token is null ||
            token.Status != RedemptionTokenStatus.Active ||
            token.ExpiresAt <= timeProvider.GetUtcNow() ||
            token.FailedAttempts >= MaximumFailedAttempts)
        {
            return token?.FailedAttempts >= MaximumFailedAttempts;
        }

        byte[] newRowVersion = Guid.CreateVersion7().ToByteArray();
        await db.RedemptionTokens
            .Where(item =>
                item.TokenHash == tokenHash &&
                item.Status == RedemptionTokenStatus.Active &&
                item.FailedAttempts < MaximumFailedAttempts)
            .ExecuteUpdateAsync(update => update
                .SetProperty(item => item.FailedAttempts, item => item.FailedAttempts + 1)
                .SetProperty(
                    item => item.Status,
                    item => item.FailedAttempts + 1 >= MaximumFailedAttempts
                        ? RedemptionTokenStatus.Cancelled
                        : RedemptionTokenStatus.Active)
                .SetProperty(item => item.RowVersion, newRowVersion),
                ct);

        RedemptionToken? updated = await db.RedemptionTokens
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.TokenHash == tokenHash, ct);
        return updated?.FailedAttempts >= MaximumFailedAttempts;
    }

    private static bool IsUsableAtProvider(
        UserCardBalance balance,
        Guid providerCategoryId,
        DateTimeOffset now)
        => balance.RemainingAmount > 0m &&
            balance.UserCard.Status == UserCardStatus.Active &&
            (balance.UserCard.ExpiresAt is null || balance.UserCard.ExpiresAt > now) &&
            (balance.CategoryId is null || balance.CategoryId == providerCategoryId);

    private static RedemptionQuoteResponse ToQuoteResponse(RedemptionAllocationPlan plan)
        => new(
            plan.TotalAmount,
            plan.Lines.Select(line => new RedemptionLineResponse(
                line.Item.Id,
                line.Item.Name,
                line.Item.Type,
                line.Quantity,
                line.Item.Price,
                line.LineTotal,
                line.Allocations.Select(allocation => new RedemptionAllocationResponse(
                    allocation.BalanceId,
                    allocation.Kind,
                    allocation.AmountOrUnitsDeducted)).ToList()))
                .ToList());

    private static RedemptionResponse ToRedemptionResponse(Redemption redemption)
        => new(
            redemption.Id,
            redemption.UserId,
            redemption.BranchId,
            redemption.ProviderId,
            redemption.TotalAmount,
            redemption.Status,
            redemption.IdempotencyKey,
            redemption.CreatedAt,
            redemption.Lines
                .OrderBy(line => line.CreatedAt)
                .Select(line => new RedemptionLineResponse(
                    line.CatalogItemId,
                    line.ItemNameSnapshot,
                    line.Type,
                    line.Quantity,
                    line.UnitPriceSnapshot,
                    line.LineTotal,
                    line.Allocations.Select(allocation => new RedemptionAllocationResponse(
                        allocation.UserCardBalanceId,
                        allocation.UserCardBalance.Kind,
                        allocation.AmountOrUnitsDeducted)).ToList()))
                .ToList());

    [DoesNotReturn]
    private static void ThrowNotCovered(bool isConfirm, bool isRejectedOnlyByCardExpiry)
    {
        if (isRejectedOnlyByCardExpiry)
        {
            ThrowBusinessFailure(
                isConfirm,
                StatusCodes.Status400BadRequest,
                CardExpiredTitle,
                "The customer's card that would cover this redemption has expired.",
                CardExpiredCode);
        }

        ThrowBusinessFailure(
            isConfirm,
            StatusCodes.Status400BadRequest,
            "Insufficient balance",
            "The customer's eligible balances cannot cover the full redemption.");
    }

    [DoesNotReturn]
    private static void ThrowBusinessFailure(
        bool isConfirm,
        int statusCode,
        string title,
        string message,
        string? code = null)
    {
        if (isConfirm)
        {
            throw new RedemptionBusinessException(statusCode, title, message, code);
        }

        throw new AppException(statusCode, title, message, code);
    }

    private static AppException TokenLockedException()
        => new(
            StatusCodes.Status423Locked,
            "QR token locked",
            "This QR token is locked after five failed redemption attempts. Ask the customer to create a new QR token.");

    private static string HashToken(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Base64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private sealed record CashierContext(Branch Branch, Provider Provider);
    private sealed record RedemptionPlanningResult(
        RedemptionAllocationPlan Plan,
        List<UserCardBalance> Balances,
        bool IsRejectedOnlyByCardExpiry);

    private sealed class RedemptionBusinessException(int statusCode, string title, string message, string? code)
        : Exception(message)
    {
        public int StatusCode { get; } = statusCode;
        public string Title { get; } = title;
        public string? Code { get; } = code;
    }
}
