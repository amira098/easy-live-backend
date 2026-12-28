using System.Data;
using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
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
        IExecutionStrategy strategy = db.Database.CreateExecutionStrategy();

        for (int attempt = 0; attempt < MaximumConcurrencyAttempts; attempt++)
        {
            try
            {
                return await strategy.ExecuteAsync(async () =>
                {
                    db.ChangeTracker.Clear();
                    await using IDbContextTransaction transaction =
                        await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                    await SqlServerApplicationLock.AcquireAsync(db, request.ProviderId, ct);

                    Provider? provider = await db.Providers.AsNoTracking()
                        .FirstOrDefaultAsync(item => item.Id == request.ProviderId, ct);
                    if (provider is null)
                    {
                        throw new NotFoundException("The provider was not found.");
                    }

                    List<Settlement> existingSettlements = await db.Settlements
                        .AsNoTracking()
                        .Where(settlement =>
                            settlement.ProviderId == provider.Id &&
                            !settlement.IsDeleted)
                        .ToListAsync(ct);
                    if (existingSettlements.Any(existing => SettlementPeriodPolicy.Overlaps(
                        new UtcPeriod(existing.PeriodStartUtc, existing.PeriodEndUtc),
                        period)))
                    {
                        throw new ConflictException(
                            "A non-deleted settlement already covers part of this provider period.",
                            "settlement_generation_conflict");
                    }

                    HashSet<Guid> settledRedemptionIds = await db.SettlementLines
                        .AsNoTracking()
                        .Where(line => line.Kind == SettlementLineKind.Redemption)
                        .Select(line => line.RedemptionId)
                        .ToHashSetAsync(ct);

                    List<Redemption> completedRedemptions = await db.Redemptions
                        .AsNoTracking()
                        .Include(redemption => redemption.Lines)
                        .Where(redemption =>
                            redemption.ProviderId == provider.Id &&
                            redemption.Status == RedemptionStatus.Completed)
                        .ToListAsync(ct);
                    Redemption[] eligibleRedemptions = completedRedemptions
                        .Where(redemption =>
                            !settledRedemptionIds.Contains(redemption.Id) &&
                            SettlementPeriodPolicy.IncludesRedemption(
                                redemption.Status,
                                redemption.CreatedAt,
                                period))
                        .ToArray();

                    HashSet<Guid> approvedRedemptionIds = await db.SettlementLines
                        .AsNoTracking()
                        .Where(line =>
                            line.Kind == SettlementLineKind.Redemption &&
                            line.Settlement.ProviderId == provider.Id &&
                            !line.Settlement.IsDeleted &&
                            (line.Settlement.Status == SettlementStatus.Approved ||
                             line.Settlement.Status == SettlementStatus.Paid))
                        .Select(line => line.RedemptionId)
                        .ToHashSetAsync(ct);
                    HashSet<Guid> adjustedRedemptionIds = await db.SettlementLines
                        .AsNoTracking()
                        .Where(line =>
                            line.Kind == SettlementLineKind.ReversalAdjustment &&
                            line.Settlement.ProviderId == provider.Id &&
                            !line.Settlement.IsDeleted)
                        .Select(line => line.RedemptionId)
                        .ToHashSetAsync(ct);
                    DateTimeOffset now = timeProvider.GetUtcNow();
                    List<Redemption> reversedRedemptions = await db.Redemptions
                        .AsNoTracking()
                        .Include(redemption => redemption.Lines)
                        .Where(redemption =>
                            redemption.ProviderId == provider.Id &&
                            redemption.Status == RedemptionStatus.Reversed)
                        .ToListAsync(ct);
                    Redemption[] adjustmentCandidates = reversedRedemptions
                        .Where(redemption =>
                            redemption.ReversedAt is { } reversedAt &&
                            reversedAt <= now &&
                            approvedRedemptionIds.Contains(redemption.Id) &&
                            !adjustedRedemptionIds.Contains(redemption.Id))
                        .ToArray();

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
                    foreach (Redemption redemption in eligibleRedemptions)
                    {
                        decimal amount = redemption.Lines.Sum(valueCalculator.Calculate);
                        SettlementLineAmounts amounts = SettlementMath.CalculateLine(
                            amount,
                            redemption.CommissionPercentSnapshot);
                        settlement.Lines.Add(new SettlementLine
                        {
                            Kind = SettlementLineKind.Redemption,
                            RedemptionId = redemption.Id,
                            Amount = amounts.Amount,
                            CommissionPercentSnapshot = redemption.CommissionPercentSnapshot,
                            CommissionAmount = amounts.CommissionAmount,
                            NetAmount = amounts.NetAmount
                        });
                    }

                    foreach (Redemption redemption in adjustmentCandidates)
                    {
                        decimal amount = redemption.Lines.Sum(valueCalculator.Calculate);
                        SettlementLineAmounts amounts = SettlementMath.CalculateLine(
                            -amount,
                            redemption.CommissionPercentSnapshot);
                        settlement.Lines.Add(new SettlementLine
                        {
                            Kind = SettlementLineKind.ReversalAdjustment,
                            RedemptionId = redemption.Id,
                            Amount = amounts.Amount,
                            CommissionPercentSnapshot = redemption.CommissionPercentSnapshot,
                            CommissionAmount = amounts.CommissionAmount,
                            NetAmount = amounts.NetAmount,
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
                    await transaction.CommitAsync(ct);
                    return SettlementResponseMapper.Map(settlement, provider.Name);
                });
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

        List<Settlement> settlements = await query.ToListAsync(ct);
        IEnumerable<Settlement> filtered = settlements;
        if (period is { } selectedPeriod)
        {
            filtered = filtered.Where(settlement => SettlementPeriodPolicy.Overlaps(
                new UtcPeriod(settlement.PeriodStartUtc, settlement.PeriodEndUtc),
                selectedPeriod));
        }

        List<Settlement> sorted = filtered
            .OrderByDescending(settlement => settlement.CreatedAt)
            .ToList();
        (int normalizedPage, int normalizedSize) = Paging.Normalize(page, pageSize);
        return new PagedResult<SettlementResponse>(
            sorted
                .Skip((normalizedPage - 1) * normalizedSize)
                .Take(normalizedSize)
                .Select(settlement => SettlementResponseMapper.Map(settlement))
                .ToList(),
            normalizedPage,
            normalizedSize,
            sorted.Count);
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
                    settlement.NetAmount,
                    settlement.Provider.Name,
                    now);
            },
            ct);

    public async Task DeleteDraftAsync(Guid adminUserId, Guid settlementId, CancellationToken ct)
    {
        IExecutionStrategy strategy = db.Database.CreateExecutionStrategy();
        try
        {
            await strategy.ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using IDbContextTransaction transaction =
                    await db.Database.BeginTransactionAsync(ct);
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
                await transaction.CommitAsync(ct);
            });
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
        csv.AppendLine("Kind,ProviderName,RedemptionId,Amount,CommissionPercentSnapshot,CommissionAmount,NetAmount,ReversalReason");
        foreach (SettlementLine line in settlement.Lines.OrderBy(line => line.CreatedAt))
        {
            csv.Append(Csv(line.Kind.ToString())).Append(',')
                .Append(Csv(settlement.Provider.Name)).Append(',')
                .Append(Csv(line.RedemptionId.ToString("D"))).Append(',')
                .Append(line.Amount.ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                .Append(line.CommissionPercentSnapshot.ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                .Append(line.CommissionAmount.ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                .Append(line.NetAmount.ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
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
        IExecutionStrategy strategy = db.Database.CreateExecutionStrategy();
        Guid? notificationId = null;
        try
        {
            SettlementResponse response = await strategy.ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using IDbContextTransaction transaction =
                    await db.Database.BeginTransactionAsync(ct);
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
                await transaction.CommitAsync(ct);
                notificationId = notification?.Id;
                return SettlementResponseMapper.Map(settlement);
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
        settlement.GrossAmount = SettlementMath.RoundMoney(
            settlement.Lines.Sum(line => line.Amount));
        settlement.CommissionAmount = SettlementMath.RoundMoney(
            settlement.Lines.Sum(line => line.CommissionAmount));
        settlement.NetAmount = SettlementMath.RoundMoney(
            settlement.Lines.Sum(line => line.NetAmount));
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
            settlement.GrossAmount,
            settlement.CommissionAmount,
            settlement.NetAmount,
            settlement.HasNegativeNet,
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
                line.CommissionPercentSnapshot,
                line.CommissionAmount,
                line.NetAmount,
                ReversalReason = line.ReversalReason ?? line.Redemption?.ReversalReason
            })
        };

    private static string Csv(string value)
    {
        string safeValue = CsvTextSafety.ProtectFormulaInjection(value);
        return $"\"{safeValue.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }
}
