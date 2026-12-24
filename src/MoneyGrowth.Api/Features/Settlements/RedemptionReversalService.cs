using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using MoneyGrowth.Api.Common.DatabaseCommands;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Observability;
using MoneyGrowth.Api.Features.Notifications;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.Settlements;

public sealed class RedemptionReversalService(
    AppDbContext db,
    TimeProvider timeProvider,
    MoneyGrowthMetrics metrics,
    INotificationDeliveryService notificationDelivery) : IRedemptionReversalService
{
    public async Task<ReverseRedemptionResponse> ReverseAsync(
        Guid adminUserId,
        Guid redemptionId,
        ReverseRedemptionRequest request,
        CancellationToken ct)
    {
        IExecutionStrategy strategy = db.Database.CreateExecutionStrategy();
        Guid? notificationId = null;
        try
        {
            ReverseRedemptionResponse response = await strategy.ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using IDbContextTransaction transaction =
                    await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                Redemption? redemption = await db.Redemptions
                    .Include(item => item.Lines)
                        .ThenInclude(line => line.Allocations)
                            .ThenInclude(allocation => allocation.UserCardBalance)
                                .ThenInclude(balance => balance.UserCard)
                    .Include(item => item.SettlementLines)
                        .ThenInclude(line => line.Settlement)
                    .FirstOrDefaultAsync(item => item.Id == redemptionId, ct);
                if (redemption is null)
                {
                    throw new NotFoundException("The redemption was not found.");
                }

                if (redemption.Status != RedemptionStatus.Completed)
                {
                    throw new ConflictException("Only a Completed redemption can be reversed, and it can be reversed once.");
                }

                DateTimeOffset now = timeProvider.GetUtcNow();
                SettlementLine? settledLine = redemption.SettlementLines
                    .FirstOrDefault(line => !line.Settlement.IsDeleted);
                bool createsAdjustment = settledLine?.Settlement.Status is
                    SettlementStatus.Approved or SettlementStatus.Paid;
                if (settledLine?.Settlement.Status == SettlementStatus.Draft)
                {
                    Settlement draft = settledLine.Settlement;
                    draft.Lines.Remove(settledLine);
                    db.SettlementLines.Remove(settledLine);
                    RecalculateTotals(draft);
                    draft.AdvanceRowVersion();
                }

                var allocations = new List<ReversalAllocationResponse>();
                foreach (RedemptionLineAllocation allocation in redemption.Lines
                    .SelectMany(line => line.Allocations))
                {
                    UserCardBalance balance = allocation.UserCardBalance;
                    UserCardStatus cardStatus = balance.UserCard.Status;
                    bool restored = cardStatus != UserCardStatus.Cancelled;
                    allocations.Add(new ReversalAllocationResponse(
                        balance.Id,
                        balance.Kind,
                        allocation.AmountOrUnitsDeducted,
                        cardStatus,
                        restored));

                    if (!restored)
                    {
                        continue;
                    }

                    balance.RemainingAmount += allocation.AmountOrUnitsDeducted;
                    balance.AdvanceRowVersion();
                    db.LedgerEntries.Add(new LedgerEntry
                    {
                        UserCardBalanceId = balance.Id,
                        Type = LedgerEntryType.Refund,
                        Amount = allocation.AmountOrUnitsDeducted,
                        BalanceAfter = balance.RemainingAmount,
                        ReferenceType = "RedemptionReversal",
                        ReferenceId = redemption.Id,
                        IdempotencyKey = $"reversal:{redemption.Id:N}:{allocation.Id:N}",
                        Note = request.Reason,
                        CreatedAt = now
                    });
                }

                string reversalNotes = allocations.Any(allocation => !allocation.Restored)
                    ? "Balances on cancelled cards were not restored."
                    : "Balances were restored to their original cards.";
                redemption.Status = RedemptionStatus.Reversed;
                redemption.ReversedAt = now;
                redemption.ReversalReason = request.Reason;
                redemption.ReversalNotes = reversalNotes;
                redemption.AdvanceRowVersion();
                db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                    adminUserId,
                    "RedemptionReversed",
                    nameof(Redemption),
                    redemption.Id,
                    new
                    {
                        redemption.Id,
                        redemption.ProviderId,
                        redemption.BranchId,
                        Reason = request.Reason,
                        ReversalNotes = reversalNotes,
                        CreatesSettlementAdjustment = createsAdjustment,
                        Allocations = allocations
                    }));

                Notification notification = NotificationFactory.RedemptionReversed(
                    redemption.UserId,
                    redemption.Id,
                    now);
                db.Notifications.Add(notification);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                notificationId = notification.Id;
                return new ReverseRedemptionResponse(
                    redemption.Id,
                    redemption.Status,
                    now,
                    request.Reason,
                    reversalNotes,
                    allocations,
                    createsAdjustment);
            });

            if (notificationId is { } createdId)
            {
                await notificationDelivery.DeliverAsync(createdId, ct);
            }

            return response;
        }
        catch (DbUpdateConcurrencyException)
        {
            metrics.RecordConcurrencyConflict();
            throw new ConflictException("The redemption or one of its balances changed during reversal.");
        }
        catch (Exception exception) when (
            DatabaseExceptionClassifier.IsTransientOrConflict(exception))
        {
            metrics.RecordConcurrencyConflict();
            if (DatabaseExceptionClassifier.IsDeadlock(exception))
            {
                throw new ServiceUnavailableException(
                    "Redemption reversal is temporarily unavailable. Retry later.",
                    "redemption_reversal_unavailable",
                    1);
            }

            throw new ConflictException(
                "The redemption conflicted with another update.",
                "redemption_reversal_conflict");
        }
    }

    private static void RecalculateTotals(Settlement settlement)
    {
        settlement.GrossAmount = SettlementMath.RoundMoney(
            settlement.Lines.Sum(line => line.Amount));
        settlement.CommissionAmount = SettlementMath.RoundMoney(
            settlement.Lines.Sum(line => line.CommissionAmount));
        settlement.NetAmount = SettlementMath.RoundMoney(
            settlement.Lines.Sum(line => line.NetAmount));
    }
}
