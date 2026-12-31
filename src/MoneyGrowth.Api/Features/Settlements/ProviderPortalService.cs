using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Pagination;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.Settlements;

public sealed class ProviderPortalService(
    AppDbContext db,
    TimeProvider timeProvider) : IProviderPortalService
{
    public async Task<PagedResult<ProviderTransactionResponse>> GetTransactionsAsync(
        Guid ownerUserId,
        Guid? branchId,
        Guid? cashierUserId,
        DateTimeOffset? from,
        DateTimeOffset? to,
        RedemptionStatus? status,
        int? page,
        int? pageSize,
        CancellationToken ct)
    {
        Provider provider = await GetOwnedProviderAsync(ownerUserId, ct);
        IQueryable<Redemption> query = TransactionQuery(provider.Id);
        if (branchId is { } branch)
        {
            query = query.Where(redemption => redemption.BranchId == branch);
        }

        if (cashierUserId is { } cashier)
        {
            query = query.Where(redemption => redemption.CashierUserId == cashier);
        }

        if (status is { } selectedStatus)
        {
            query = query.Where(redemption => redemption.Status == selectedStatus);
        }

        if (from is { } earliest)
        {
            query = query.Where(redemption => redemption.CreatedAt >= earliest);
        }

        if (to is { } latest)
        {
            query = query.Where(redemption => redemption.CreatedAt <= latest);
        }

        PagedResult<Redemption> transactions = await query
            .OrderByDescending(redemption => redemption.CreatedAt)
            .ThenByDescending(redemption => redemption.Id)
            .ToPagedResultAsync(page, pageSize, ct);
        return transactions.Map(ToTransactionResponse);
    }

    public async Task<ProviderTransactionResponse> GetTransactionAsync(
        Guid ownerUserId,
        Guid transactionId,
        CancellationToken ct)
    {
        Provider provider = await GetOwnedProviderAsync(ownerUserId, ct);
        Redemption? redemption = await TransactionQuery(provider.Id)
            .FirstOrDefaultAsync(item => item.Id == transactionId, ct);
        return redemption is null
            ? throw new NotFoundException("The provider transaction was not found.")
            : ToTransactionResponse(redemption);
    }

    public async Task<ProviderDashboardResponse> GetDashboardAsync(Guid ownerUserId, CancellationToken ct)
    {
        Provider provider = await GetOwnedProviderAsync(ownerUserId, ct);
        DateOnly today = CairoPeriodResolver.CairoDate(timeProvider.GetUtcNow());
        UtcPeriod todayPeriod = CairoPeriodResolver.GetCalendarDays(today, 1);
        UtcPeriod last7DaysPeriod = CairoPeriodResolver.GetCalendarDays(today.AddDays(-6), 7);
        UtcPeriod last30DaysPeriod = CairoPeriodResolver.GetCalendarDays(today.AddDays(-29), 30);

        // The three windows end at the same instant, so the 30-day one contains the others.
        IQueryable<Redemption> last30Days = db.Redemptions
            .AsNoTracking()
            .Where(redemption => redemption.ProviderId == provider.Id)
            .CompletedWithin(last30DaysPeriod);
        var windows = await last30Days
            .GroupBy(_ => 1)
            .Select(group => new
            {
                TodayCount = group.Count(item => item.CreatedAt >= todayPeriod.Start),
                TodayAmount = group.Sum(item =>
                    item.CreatedAt >= todayPeriod.Start ? item.TotalAmount : 0m),
                Last7DaysCount = group.Count(item => item.CreatedAt >= last7DaysPeriod.Start),
                Last7DaysAmount = group.Sum(item =>
                    item.CreatedAt >= last7DaysPeriod.Start ? item.TotalAmount : 0m),
                Last30DaysCount = group.Count(),
                Last30DaysAmount = group.Sum(item => item.TotalAmount)
            })
            .FirstOrDefaultAsync(ct);
        var branches = await last30Days
            .GroupBy(redemption => new { redemption.BranchId, redemption.Branch.Name })
            .Select(group => new
            {
                group.Key.BranchId,
                group.Key.Name,
                Count = group.Count(),
                Amount = group.Sum(redemption => redemption.TotalAmount)
            })
            .OrderByDescending(branch => branch.Amount)
            .ThenBy(branch => branch.BranchId)
            .ToListAsync(ct);

        return new ProviderDashboardResponse(
            new RedemptionWindowSummary(windows?.TodayCount ?? 0, windows?.TodayAmount ?? 0m),
            new RedemptionWindowSummary(windows?.Last7DaysCount ?? 0, windows?.Last7DaysAmount ?? 0m),
            new RedemptionWindowSummary(windows?.Last30DaysCount ?? 0, windows?.Last30DaysAmount ?? 0m),
            branches
                .Select(branch => new ProviderBranchSummary(
                    branch.BranchId,
                    branch.Name,
                    branch.Count,
                    branch.Amount))
                .ToList(),
            await GetTopItemsAsync(last30Days, byAmount: false, ct),
            await GetTopItemsAsync(last30Days, byAmount: true, ct));
    }

    public async Task<PagedResult<SettlementResponse>> GetSettlementsAsync(
        Guid ownerUserId,
        int? page,
        int? pageSize,
        CancellationToken ct)
    {
        Provider provider = await GetOwnedProviderAsync(ownerUserId, ct);
        PagedResult<Settlement> settlements = await SettlementQuery(provider.Id)
            .OrderByDescending(settlement => settlement.PeriodStartUtc)
            .ThenByDescending(settlement => settlement.Id)
            .ToPagedResultAsync(page, pageSize, ct);
        return settlements.Map(ToSettlementResponse);
    }

    public async Task<SettlementResponse> GetSettlementAsync(
        Guid ownerUserId,
        Guid settlementId,
        CancellationToken ct)
    {
        Provider provider = await GetOwnedProviderAsync(ownerUserId, ct);
        Settlement? settlement = await SettlementQuery(provider.Id)
            .FirstOrDefaultAsync(item => item.Id == settlementId, ct);
        return settlement is null
            ? throw new NotFoundException("The provider settlement was not found.")
            : ToSettlementResponse(settlement);
    }

    private IQueryable<Redemption> TransactionQuery(Guid providerId)
        => db.Redemptions
            .AsNoTracking()
            .Include(redemption => redemption.User)
            .Include(redemption => redemption.Branch)
            .Include(redemption => redemption.Lines)
            .Where(redemption => redemption.ProviderId == providerId);

    private IQueryable<Settlement> SettlementQuery(Guid providerId)
        => db.Settlements
            .AsNoTracking()
            .Include(settlement => settlement.Provider)
            .Include(settlement => settlement.Lines)
                .ThenInclude(line => line.Redemption)
            .Where(settlement =>
                settlement.ProviderId == providerId &&
                !settlement.IsDeleted &&
                (settlement.Status == SettlementStatus.Approved ||
                 settlement.Status == SettlementStatus.Paid));

    private async Task<Provider> GetOwnedProviderAsync(Guid ownerUserId, CancellationToken ct)
        => await db.Providers.AsNoTracking()
            .FirstOrDefaultAsync(provider => provider.OwnerUserId == ownerUserId, ct)
            ?? throw new NotFoundException("The provider profile was not found.");

    private static ProviderTransactionResponse ToTransactionResponse(Redemption redemption)
        => new(
            redemption.Id,
            redemption.CreatedAt,
            redemption.BranchId,
            redemption.Branch.Name,
            redemption.CashierUserId,
            redemption.User.DisplayName ?? "Customer",
            redemption.TotalAmount,
            redemption.Status,
            redemption.Lines
                .OrderBy(line => line.CreatedAt)
                .ThenBy(line => line.Id)
                .Select(line => new ProviderTransactionLineResponse(
                    line.CatalogItemId,
                    line.ItemNameSnapshot,
                    line.Type,
                    line.Quantity,
                    line.UnitPriceSnapshot,
                    line.LineTotal))
                .ToList());

    private static SettlementResponse ToSettlementResponse(Settlement settlement)
        => SettlementResponseMapper.Map(settlement);

    private async Task<IReadOnlyList<ProviderTopItem>> GetTopItemsAsync(
        IQueryable<Redemption> redemptions,
        bool byAmount,
        CancellationToken ct)
    {
        string ordinal = db.OrdinalCollation;
        IQueryable<RedemptionLine> lines = redemptions.SelectMany(redemption => redemption.Lines);
        var items = lines
            .GroupBy(line => line.CatalogItemId)
            .Select(group => new
            {
                ItemId = group.Key,
                Quantity = group.Sum(line => line.Quantity),
                Amount = group.Sum(line => line.LineTotal)
            })
            .Select(item => new
            {
                item.ItemId,
                item.Quantity,
                item.Amount,
                // The name is a snapshot on each line, so a renamed item is listed under its latest name.
                Name = lines
                    .Where(line => line.CatalogItemId == item.ItemId)
                    .OrderByDescending(line => line.CreatedAt)
                    .ThenByDescending(line => line.Id)
                    .Select(line => line.ItemNameSnapshot)
                    .First()
            });
        var ranked = byAmount
            ? items.OrderByDescending(item => item.Amount).ThenByDescending(item => item.Quantity)
            : items.OrderByDescending(item => item.Quantity).ThenByDescending(item => item.Amount);
        var top = await ranked
            .ThenBy(item => EF.Functions.Collate(item.Name, ordinal))
            .ThenBy(item => item.ItemId)
            .Take(5)
            .ToListAsync(ct);
        return top
            .Select(item => new ProviderTopItem(item.ItemId, item.Name, item.Quantity, item.Amount))
            .ToList();
    }
}
