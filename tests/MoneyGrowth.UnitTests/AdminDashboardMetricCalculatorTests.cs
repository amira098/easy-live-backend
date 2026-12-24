using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.AdminDashboard;

namespace MoneyGrowth.UnitTests;

public sealed class AdminDashboardMetricCalculatorTests
{
    [Fact]
    public void LiabilityAccumulator_KeepsCurrencyAndUnitsSeparateAndExcludesExpiredOrCancelledCards()
    {
        DateTimeOffset asOf = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var accumulator = new LiabilityMetricAccumulator();

        accumulator.Add(
            CardPlanEntitlementKind.GoodsCredit,
            null,
            "All categories",
            12m,
            UserCardStatus.Active,
            asOf.AddDays(1),
            asOf);
        accumulator.Add(
            CardPlanEntitlementKind.ServiceUnits,
            null,
            "All categories",
            3m,
            UserCardStatus.Active,
            null,
            asOf);
        accumulator.Add(
            CardPlanEntitlementKind.GoodsCredit,
            null,
            "All categories",
            99m,
            UserCardStatus.Active,
            asOf.AddTicks(-1),
            asOf);
        accumulator.Add(
            CardPlanEntitlementKind.GoodsCredit,
            null,
            "All categories",
            88m,
            UserCardStatus.Expired,
            asOf.AddDays(1),
            asOf);
        accumulator.Add(
            CardPlanEntitlementKind.ServiceCredit,
            null,
            "All categories",
            77m,
            UserCardStatus.Cancelled,
            asOf.AddDays(1),
            asOf);

        IReadOnlyList<BalanceKindTotal> totals = accumulator.ToTotals();

        BalanceKindTotal goods = Assert.Single(totals, total =>
            total.Kind == CardPlanEntitlementKind.GoodsCredit);
        BalanceKindTotal units = Assert.Single(totals, total =>
            total.Kind == CardPlanEntitlementKind.ServiceUnits);
        Assert.Equal(12m, goods.RemainingAmount);
        Assert.Equal("currency", goods.Unit);
        Assert.Equal(3m, units.RemainingAmount);
        Assert.Equal("units", units.Unit);
        Assert.DoesNotContain(totals, total => total.Kind == CardPlanEntitlementKind.ServiceCredit);
    }

    [Fact]
    public void RedemptionAccumulator_ExcludesReversedRedemptionsUnlessExplicitlyIncluded()
    {
        var completedOnly = new RedemptionMetricAccumulator();
        completedOnly.Add(RedemptionStatus.Completed, 25m, 1);
        completedOnly.Add(RedemptionStatus.Reversed, 90m, 1);

        var includingReversed = new RedemptionMetricAccumulator(includeReversed: true);
        includingReversed.Add(RedemptionStatus.Completed, 25m, 1);
        includingReversed.Add(RedemptionStatus.Reversed, 90m, 1);

        Assert.Equal(25m, completedOnly.RedeemedValue);
        Assert.Equal(1, completedOnly.RedemptionCount);
        Assert.Equal(115m, includingReversed.RedeemedValue);
        Assert.Equal(2, includingReversed.RedemptionCount);
    }

    [Fact]
    public void RevenueEligibility_IncludesActiveAndExpiredCardsButNotCancelledOrPendingCards()
    {
        Assert.True(AdminDashboardMetricCalculator.IncludesRevenueCard(UserCardStatus.Active));
        Assert.True(AdminDashboardMetricCalculator.IncludesRevenueCard(UserCardStatus.Expired));
        Assert.False(AdminDashboardMetricCalculator.IncludesRevenueCard(UserCardStatus.Cancelled));
        Assert.False(AdminDashboardMetricCalculator.IncludesRevenueCard(UserCardStatus.PendingPayment));
    }
}
