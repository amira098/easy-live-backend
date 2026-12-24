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
}
