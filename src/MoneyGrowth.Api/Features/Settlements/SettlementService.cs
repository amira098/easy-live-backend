using System.Data;
using System.Globalization;
using System.Linq.Expressions;
using System.Text;
using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Common.Csv;
using MoneyGrowth.Api.Common.DatabaseCommands;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Observability;
using MoneyGrowth.Api.Common.Pagination;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.Notifications;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.Settlements;

public sealed class SettlementService(
    AppDbContext db,
    ISettlementValueCalculator valueCalculator,
    TimeProvider timeProvider,
    MoneyGrowthMetrics metrics,
    INotificationDeliveryService notificationDelivery) : ISettlementService
{
    private const int MaximumConcurrencyAttempts = 3;

    public async Task<SettlementResponse> GenerateAsync(
        Guid adminUserId,
        GenerateSettlementRequest request,
        CancellationToken ct)
    {
        UtcPeriod period = CairoPeriodResolver.ResolveInclusiveDates(
            request.PeriodStart,
            request.PeriodEnd);

        for (int attempt = 0; attempt < MaximumConcurrencyAttempts; attempt++)
        {
            try
            {
                return await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
                {
                    await SqlServerApplicationLock.AcquireAsync(
                        db,
                        $"settlement:{request.ProviderId:D}",
                        () => new ConflictException(
                            "Settlement generation is already in progress for this provider.",
                            "settlement_generation_conflict"),
                        ct);

                    Provider? provider = await db.Providers.AsNoTracking()
                        .FirstOrDefaultAsync(item => item.Id == request.ProviderId, ct);
                    if (provider is null)
                    {
                        throw new NotFoundException("The provider was not found.");
                    }

                    bool overlapsExisting = await db.Settlements
                        .Where(settlement =>
                            settlement.ProviderId == provider.Id &&
                            !settlement.IsDeleted)
                        .OverlappingPeriod(period)
                        .AnyAsync(ct);
                    if (overlapsExisting)
                    {
                        throw new ConflictException(
                            "A non-deleted settlement already covers part of this provider period.",
                            "settlement_generation_conflict");
                    }

                    Expression<Func<RedemptionLine, decimal>> lineAmount = valueCalculator.LineAmount;
                    var eligibleRedemptions = await db.Redemptions
                        .Where(redemption => redemption.ProviderId == provider.Id)
                        .CompletedWithin(period)
                        .Where(redemption => !db.SettlementLines.Any(line =>
                            line.Kind == SettlementLineKind.Redemption &&
                            line.RedemptionId == redemption.Id))
                        .OrderBy(redemption => redemption.CreatedAt)
                        .ThenBy(redemption => redemption.Id)
                        .Select(redemption => new
                        {
                            redemption.Id,
                            Amount = redemption.Lines.AsQueryable().Sum(lineAmount)
                        })
                        .ToListAsync(ct);

                    DateTimeOffset now = timeProvider.GetUtcNow();
                    var adjustmentCandidates = await db.Redemptions
                        .Where(redemption =>
                            redemption.ProviderId == provider.Id &&
                            redemption.Status == RedemptionStatus.Reversed &&
                            redemption.ReversedAt <= now &&
                            db.SettlementLines.Any(line =>
                                line.Kind == SettlementLineKind.Redemption &&
                                line.RedemptionId == redemption.Id &&
                                line.Settlement.ProviderId == provider.Id &&
                                !line.Settlement.IsDeleted &&
                                (line.Settlement.Status == SettlementStatus.Approved ||
                                 line.Settlement.Status == SettlementStatus.Paid)) &&
                            !db.SettlementLines.Any(line =>
                                line.Kind == SettlementLineKind.ReversalAdjustment &&
                                line.RedemptionId == redemption.Id &&
                                line.Settlement.ProviderId == provider.Id &&
                                !line.Settlement.IsDeleted))
                        .OrderBy(redemption => redemption.ReversedAt)
                        .ThenBy(redemption => redemption.Id)
                        .Select(redemption => new
                        {
                            redemption.Id,
                            redemption.ReversalReason,
                            Amount = redemption.Lines.AsQueryable().Sum(lineAmount)
                        })
                        .ToListAsync(ct);

                    var settlement = new Settlement
                    {
                        ProviderId = provider.Id,
                        CreatedAt = now,
                        PeriodStart = request.PeriodStart,
                        PeriodEnd = request.PeriodEnd,
                        PeriodStartUtc = period.Start,
                        PeriodEndUtc = period.End,
                        Status = SettlementStatus.Draft
                    };
                    foreach (var redemption in eligibleRedemptions)
                    {
                        settlement.Lines.Add(new SettlementLine
                        {
                            Kind = SettlementLineKind.Redemption,
                            RedemptionId = redemption.Id,
                            Amount = redemption.Amount
                        });
                    }

                    foreach (var redemption in adjustmentCandidates)
                    {
                        settlement.Lines.Add(new SettlementLine
                        {
                            Kind = SettlementLineKind.ReversalAdjustment,
                            RedemptionId = redemption.Id,
                            Amount = -redemption.Amount,
                            ReversalReason = redemption.ReversalReason
                        });
                    }

                    RecalculateTotals(settlement);
                    db.Settlements.Add(settlement);
                    db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                        adminUserId,
                        "SettlementGenerated",
                        nameof(Settlement),
                        settlement.Id,
                        Snapshot(settlement, provider.Name)));
                    await db.SaveChangesAsync(ct);
                    return SettlementResponseMapper.Map(settlement, provider.Name);
                }, ct, IsolationLevel.Serializable);
            }
            catch (DbUpdateConcurrencyException)
            {
                metrics.RecordConcurrencyConflict();
                throw new ConflictException(
                    "The settlement changed during generation; retry the request.",
                    "settlement_generation_conflict");
            }
            catch (Exception exception) when (
                DatabaseExceptionClassifier.IsTransientOrConflict(exception))
            {
                metrics.RecordConcurrencyConflict();
                db.ChangeTracker.Clear();
                if (attempt + 1 == MaximumConcurrencyAttempts)
                {
                    if (DatabaseExceptionClassifier.IsDeadlock(exception))
                    {
                        throw new ServiceUnavailableException(
                            "Settlement generation is temporarily unavailable. Retry later.",
                            "settlement_generation_unavailable",
                            1);
                    }

                    throw new ConflictException(
                        "A live settlement line already exists for this provider period.",
                        "settlement_generation_conflict");
                }

                await Task.Delay(
                    TimeSpan.FromMilliseconds(Random.Shared.Next(10, 50)),
                    ct);
            }
        }

        throw new ConflictException(
            "The settlement generation conflicted with another request.",
            "settlement_generation_conflict");
    }

    public async Task<PagedResult<SettlementResponse>> GetAllAsync(
        Guid? providerId,
        SettlementStatus? status,
        DateOnly? periodStart,
        DateOnly? periodEnd,
        int? page,
        int? pageSize,
        CancellationToken ct)
    {
        if (periodStart.HasValue != periodEnd.HasValue)
        {
            throw new AppException(
                StatusCodes.Status400BadRequest,
                "Invalid period filter",
                "Both periodStart and periodEnd must be supplied together.");
        }

        UtcPeriod? period = periodStart is { } start && periodEnd is { } end
            ? CairoPeriodResolver.ResolveInclusiveDates(start, end)
            : null;
        IQueryable<Settlement> query = SettlementDetailsQuery()
            .Where(settlement => !settlement.IsDeleted);
        if (providerId is { } selectedProvider)
        {
            query = query.Where(settlement => settlement.ProviderId == selectedProvider);
        }

        if (status is { } selectedStatus)
        {
            query = query.Where(settlement => settlement.Status == selectedStatus);
        }

        if (period is { } selectedPeriod)
        {
            query = query.OverlappingPeriod(selectedPeriod);
        }

        PagedResult<Settlement> settlements = await query
            .OrderByDescending(settlement => settlement.CreatedAt)
            .ThenByDescending(settlement => settlement.Id)
            .ToPagedResultAsync(page, pageSize, ct);
        return settlements.Map(settlement => SettlementResponseMapper.Map(settlement));
    }

    public async Task<SettlementResponse> GetByIdAsync(Guid settlementId, CancellationToken ct)
    {
        Settlement? settlement = await SettlementDetailsQuery()
            .FirstOrDefaultAsync(item => item.Id == settlementId && !item.IsDeleted, ct);
        return settlement is null
            ? throw new NotFoundException("The settlement was not found.")
            : SettlementResponseMapper.Map(settlement);
    }

    public async Task<SettlementResponse> ApproveAsync(
        Guid adminUserId,
        Guid settlementId,
        CancellationToken ct)
        => await UpdateSettlementAsync(
            adminUserId,
            settlementId,
            "SettlementApproved",
            (settlement, now) =>
            {
                if (settlement.Status != SettlementStatus.Draft || settlement.IsDeleted)
                {
                    throw new ConflictException("Only a live Draft settlement can be approved.");
                }

                settlement.Status = SettlementStatus.Approved;
                settlement.ApprovedAt = now;
                settlement.ApprovedBy = adminUserId;
                settlement.AdvanceRowVersion();
                return null;
            },
            ct);

    public async Task<SettlementResponse> PayAsync(
        Guid adminUserId,
        Guid settlementId,
        PaySettlementRequest request,
        CancellationToken ct)
        => await UpdateSettlementAsync(
            adminUserId,
            settlementId,
            "SettlementPaid",
            (settlement, now) =>
            {
                if (settlement.Status != SettlementStatus.Approved || settlement.IsDeleted)
                {
                    throw new ConflictException("Only a live Approved settlement can be marked Paid.");
                }

                settlement.Status = SettlementStatus.Paid;
                settlement.PaidAt = now;
                settlement.PaidBy = adminUserId;
                settlement.PaymentReference = request.PaymentReference;
                settlement.AdvanceRowVersion();
                return NotificationFactory.SettlementPaid(
                    settlement.Provider.OwnerUserId,
                    settlement.Id,
                    settlement.TotalAmount,
                    settlement.Provider.Name,
                    now);
            },
            ct);

    public async Task DeleteDraftAsync(Guid adminUserId, Guid settlementId, CancellationToken ct)
    {
        try
        {
            await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
            {
                Settlement? settlement = await SettlementDetailsQuery(tracking: true)
                    .FirstOrDefaultAsync(item => item.Id == settlementId && !item.IsDeleted, ct);
                if (settlement is null)
                {
                    throw new NotFoundException("The settlement was not found.");
                }

                if (settlement.Status != SettlementStatus.Draft)
                {
                    throw new ConflictException("Only a Draft settlement can be deleted.");
                }

                object snapshot = Snapshot(settlement);
                db.SettlementLines.RemoveRange(settlement.Lines);
                settlement.IsDeleted = true;
                settlement.DeletedAt = timeProvider.GetUtcNow();
                settlement.AdvanceRowVersion();
                db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                    adminUserId,
                    "SettlementDeleted",
                    nameof(Settlement),
                    settlement.Id,
                    snapshot));
                await db.SaveChangesAsync(ct);
            }, ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            metrics.RecordConcurrencyConflict();
            throw new ConflictException("The settlement changed while it was being deleted.");
        }
    }

    public async Task<SettlementCsvResponse> ExportAsync(Guid settlementId, CancellationToken ct)
    {
        Settlement? settlement = await SettlementDetailsQuery()
            .FirstOrDefaultAsync(item => item.Id == settlementId && !item.IsDeleted, ct);
        if (settlement is null)
        {
            throw new NotFoundException("The settlement was not found.");
        }

        var csv = new StringBuilder();
        csv.AppendLine("Kind,ProviderName,RedemptionId,Amount,ReversalReason");
        foreach (SettlementLine line in settlement.Lines
            .OrderBy(line => line.CreatedAt)
            .ThenBy(line => line.Id))
        {
            csv.Append(Csv(line.Kind.ToString())).Append(',')
                .Append(Csv(settlement.Provider.Name)).Append(',')
                .Append(Csv(line.RedemptionId.ToString("D"))).Append(',')
                .Append(line.Amount.ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                .AppendLine(Csv(line.ReversalReason ?? line.Redemption?.ReversalReason ?? string.Empty));
        }

        byte[] body = Encoding.UTF8.GetBytes(csv.ToString());
        byte[] bom = [0xEF, 0xBB, 0xBF];
        byte[] content = new byte[bom.Length + body.Length];
        bom.CopyTo(content, 0);
        body.CopyTo(content, bom.Length);
        return new SettlementCsvResponse(content, $"settlement-{settlement.Id:N}.csv");
    }

    private async Task<SettlementResponse> UpdateSettlementAsync(
        Guid adminUserId,
        Guid settlementId,
        string auditAction,
        Func<Settlement, DateTimeOffset, Notification?> update,
        CancellationToken ct)
    {
        try
        {
            (SettlementResponse Response, Guid? NotificationId) outcome =
                await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
            {
                Settlement? settlement = await SettlementDetailsQuery(tracking: true)
                    .FirstOrDefaultAsync(item => item.Id == settlementId && !item.IsDeleted, ct);
                if (settlement is null)
                {
                    throw new NotFoundException("The settlement was not found.");
                }

                Notification? notification = update(settlement, timeProvider.GetUtcNow());
                if (notification is not null)
                {
                    db.Notifications.Add(notification);
                }

                db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                    adminUserId,
                    auditAction,
                    nameof(Settlement),
                    settlement.Id,
                    Snapshot(settlement)));
                await db.SaveChangesAsync(ct);
                return (SettlementResponseMapper.Map(settlement), notification?.Id);
            }, ct);

            if (outcome.NotificationId is { } createdId)
            {
                await notificationDelivery.DeliverAsync(createdId, ct);
            }

            return outcome.Response;
        }
        catch (DbUpdateConcurrencyException)
        {
            metrics.RecordConcurrencyConflict();
            throw new ConflictException("The settlement changed during the status transition.");
        }
        catch (Exception exception) when (
            DatabaseExceptionClassifier.IsTransientOrConflict(exception))
        {
            metrics.RecordConcurrencyConflict();
            if (DatabaseExceptionClassifier.IsDeadlock(exception))
            {
                throw new ServiceUnavailableException(
                    "The settlement update is temporarily unavailable. Retry later.",
                    "settlement_update_unavailable",
                    1);
            }

            throw new ConflictException(
                "The settlement conflicted with another update.",
                "settlement_update_conflict");
        }
    }

    private IQueryable<Settlement> SettlementDetailsQuery(bool tracking = false)
    {
        IQueryable<Settlement> query = db.Settlements
            .Include(settlement => settlement.Provider)
            .Include(settlement => settlement.Lines)
                .ThenInclude(line => line.Redemption);
        return tracking ? query : query.AsNoTracking();
    }

    private static void RecalculateTotals(Settlement settlement)
    {
        settlement.TotalAmount = SettlementMath.RoundMoney(
            settlement.Lines.Sum(line => line.Amount));
    }

    private static object Snapshot(Settlement settlement, string? providerName = null)
        => new
        {
            settlement.Id,
            settlement.ProviderId,
            ProviderName = providerName ?? settlement.Provider?.Name,
            settlement.PeriodStart,
            settlement.PeriodEnd,
            settlement.PeriodStartUtc,
            settlement.PeriodEndUtc,
            settlement.Status,
            settlement.CreatedAt,
            settlement.TotalAmount,
            settlement.HasNegativeTotal,
            settlement.ApprovedAt,
            settlement.ApprovedBy,
            settlement.PaidAt,
            settlement.PaidBy,
            settlement.PaymentReference,
            settlement.Notes,
            Lines = settlement.Lines.Select(line => new
            {
                line.Id,
                line.RedemptionId,
                line.Kind,
                line.Amount,
                ReversalReason = line.ReversalReason ?? line.Redemption?.ReversalReason
            })
        };

    private static string Csv(string value)
    {
        string safeValue = CsvTextSafety.ProtectFormulaInjection(value);
        return $"\"{safeValue.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }
}
