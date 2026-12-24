using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.AdminDashboard;

public static class AdminDashboardMetricCalculator
{
    public static bool IncludesRevenueCard(UserCardStatus status)
        => status is UserCardStatus.Active or UserCardStatus.Expired;

    public static bool IncludesLiability(
        UserCardStatus status,
        DateTimeOffset? expiresAt,
        DateTimeOffset asOf,
        bool includeExpired = false)
    {
        if (includeExpired)
        {
            return status is UserCardStatus.Active or UserCardStatus.Expired;
        }

        return status == UserCardStatus.Active &&
            (expiresAt is null || expiresAt > asOf);
    }

    public static bool IncludesRedemption(RedemptionStatus status, bool includeReversed)
        => status == RedemptionStatus.Completed ||
            (includeReversed && status == RedemptionStatus.Reversed);
}

public sealed class LiabilityMetricAccumulator
{
    private readonly Dictionary<(CardPlanEntitlementKind Kind, Guid? CategoryId, string CategoryName), decimal> totals = [];

    public void Add(
        CardPlanEntitlementKind kind,
        Guid? categoryId,
        string categoryName,
        decimal remainingAmount,
        UserCardStatus cardStatus,
        DateTimeOffset? expiresAt,
        DateTimeOffset asOf,
        bool includeExpired = false)
    {
        if (remainingAmount <= 0m ||
            !AdminDashboardMetricCalculator.IncludesLiability(
                cardStatus,
                expiresAt,
                asOf,
                includeExpired))
        {
            return;
        }

        var key = (kind, categoryId, categoryName);
        totals[key] = totals.GetValueOrDefault(key) + remainingAmount;
    }

    public IReadOnlyList<BalanceKindTotal> ToTotals()
        => totals
            .OrderBy(item => item.Key.Kind)
            .ThenBy(item => item.Key.CategoryName, StringComparer.Ordinal)
            .Select(item => new BalanceKindTotal(
                item.Key.Kind,
                item.Key.CategoryId,
                item.Key.CategoryName,
                item.Key.Kind == CardPlanEntitlementKind.ServiceUnits ? "units" : "currency",
                item.Value))
            .ToList();
}

public sealed class RedemptionMetricAccumulator(bool includeReversed = false)
{
    public decimal RedeemedValue { get; private set; }
    public int RedemptionCount { get; private set; }

    public void Add(RedemptionStatus status, decimal redeemedValue, int redemptionCount)
    {
        if (!AdminDashboardMetricCalculator.IncludesRedemption(status, includeReversed))
        {
            return;
        }

        RedeemedValue += redeemedValue;
        RedemptionCount += redemptionCount;
    }
}
