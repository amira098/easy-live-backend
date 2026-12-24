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

        List<Redemption> transactions = await query.ToListAsync(ct);
        IEnumerable<Redemption> filtered = transactions
            .Where(redemption => from is null || redemption.CreatedAt >= from.Value)
            .Where(redemption => to is null || redemption.CreatedAt <= to.Value)
            .OrderByDescending(redemption => redemption.CreatedAt);
        (int normalizedPage, int normalizedSize) = Paging.Normalize(page, pageSize);
        List<Redemption> sorted = filtered.ToList();
        return new PagedResult<ProviderTransactionResponse>(
            sorted
                .Skip((normalizedPage - 1) * normalizedSize)
                .Take(normalizedSize)
                .Select(ToTransactionResponse)
                .ToList(),
            normalizedPage,
            normalizedSize,
            sorted.Count);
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

        List<Redemption> completed = await db.Redemptions
            .AsNoTracking()
            .Include(redemption => redemption.Branch)
            .Include(redemption => redemption.Lines)
            .Where(redemption =>
                redemption.ProviderId == provider.Id &&
                redemption.Status == RedemptionStatus.Completed)
            .ToListAsync(ct);

        Redemption[] last30Days = completed
            .Where(redemption => SettlementPeriodPolicy.IncludesRedemption(
                redemption.Status,
                redemption.CreatedAt,
                last30DaysPeriod))
            .ToArray();
        return new ProviderDashboardResponse(
            Summarize(completed, todayPeriod),
            Summarize(completed, last7DaysPeriod),
            Summarize(completed, last30DaysPeriod),
            last30Days
                .GroupBy(redemption => new { redemption.BranchId, redemption.Branch.Name })
                .Select(group => new ProviderBranchSummary(
                    group.Key.BranchId,
                    group.Key.Name,
                    group.Count(),
                    group.Sum(redemption => redemption.TotalAmount)))
                .OrderByDescending(branch => branch.GrossAmount)
                .ToList(),
            AggregateTopItems(last30Days, byAmount: false),
            AggregateTopItems(last30Days, byAmount: true));
    }

    public async Task<PagedResult<SettlementResponse>> GetSettlementsAsync(
        Guid ownerUserId,
        int? page,
        int? pageSize,
        CancellationToken ct)
    {
        Provider provider = await GetOwnedProviderAsync(ownerUserId, ct);
        List<Settlement> settlements = (await SettlementQuery(provider.Id).ToListAsync(ct))
            .OrderByDescending(settlement => settlement.PeriodStartUtc)
            .ToList();
        (int normalizedPage, int normalizedSize) = Paging.Normalize(page, pageSize);
        return new PagedResult<SettlementResponse>(
            settlements
                .Skip((normalizedPage - 1) * normalizedSize)
                .Take(normalizedSize)
                .Select(ToSettlementResponse)
                .ToList(),
            normalizedPage,
            normalizedSize,
            settlements.Count);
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
            redemption.CommissionPercentSnapshot,
            redemption.Status,
            redemption.Lines
                .OrderBy(line => line.CreatedAt)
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

    private static RedemptionWindowSummary Summarize(
        IEnumerable<Redemption> redemptions,
        UtcPeriod period)
    {
        Redemption[] included = redemptions
            .Where(redemption => SettlementPeriodPolicy.IncludesRedemption(
                redemption.Status,
                redemption.CreatedAt,
                period))
            .ToArray();
        return new RedemptionWindowSummary(
            included.Length,
            included.Sum(redemption => redemption.TotalAmount));
    }

    private static IReadOnlyList<ProviderTopItem> AggregateTopItems(
        IEnumerable<Redemption> redemptions,
        bool byAmount)
    {
        ProviderTopItem[] items = redemptions
            .SelectMany(redemption => redemption.Lines)
            .GroupBy(line => line.CatalogItemId)
            .Select(group => new ProviderTopItem(
                group.Key,
                group.OrderByDescending(line => line.CreatedAt).First().ItemNameSnapshot,
                group.Sum(line => line.Quantity),
                group.Sum(line => line.LineTotal)))
            .ToArray();
        return (byAmount
                ? items.OrderByDescending(item => item.Amount).ThenByDescending(item => item.Quantity)
                : items.OrderByDescending(item => item.Quantity).ThenByDescending(item => item.Amount))
            .ThenBy(item => item.ItemName, StringComparer.Ordinal)
            .Take(5)
            .ToList();
    }
}
