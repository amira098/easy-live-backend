using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.Settlements;

public static class SettlementPeriodPolicy
{
    public static bool IncludesRedemption(
        RedemptionStatus status,
        DateTimeOffset createdAt,
        UtcPeriod period)
        => status == RedemptionStatus.Completed &&
            createdAt >= period.Start &&
            createdAt < period.End;

    public static bool Overlaps(UtcPeriod first, UtcPeriod second)
        => first.Start < second.End && first.End > second.Start;

    /// <summary><see cref="IncludesRedemption"/> as a query filter.</summary>
    public static IQueryable<Redemption> CompletedWithin(
        this IQueryable<Redemption> redemptions,
        UtcPeriod period)
        => redemptions.Where(redemption =>
            redemption.Status == RedemptionStatus.Completed &&
            redemption.CreatedAt >= period.Start &&
            redemption.CreatedAt < period.End);

    /// <summary><see cref="Overlaps"/> as a query filter.</summary>
    public static IQueryable<Settlement> OverlappingPeriod(
        this IQueryable<Settlement> settlements,
        UtcPeriod period)
        => settlements.Where(settlement =>
            settlement.PeriodStartUtc < period.End &&
            settlement.PeriodEndUtc > period.Start);
}
