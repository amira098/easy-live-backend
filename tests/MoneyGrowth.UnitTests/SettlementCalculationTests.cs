using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.Settlements;

namespace MoneyGrowth.UnitTests;

public sealed class SettlementCalculationTests
{
    [Fact]
    public void ValueCalculatorUsesLinePriceSnapshotAndQuantity()
    {
        var calculator = new SettlementValueCalculator();
        var line = new RedemptionLine
        {
            UnitPriceSnapshot = 12.34m,
            Quantity = 3,
            LineTotal = 1m
        };

        Assert.Equal(37.02m, calculator.Calculate(line));
    }

    [Fact]
    public void SettlementValueIsTheAmountCalculatedForTheProvider()
    {
        var calculator = new SettlementValueCalculator();
        var line = new RedemptionLine
        {
            UnitPriceSnapshot = 100m,
            Quantity = 1
        };

        Assert.Equal(100m, calculator.Calculate(line));
    }

    [Fact]
    public void SettlementValueRoundingIsHalfAwayFromZero()
    {
        var calculator = new SettlementValueCalculator();
        var positive = new RedemptionLine { UnitPriceSnapshot = 0.005m, Quantity = 1 };
        var negative = new RedemptionLine { UnitPriceSnapshot = -0.005m, Quantity = 1 };

        Assert.Equal(0.01m, calculator.Calculate(positive));
        Assert.Equal(-0.01m, calculator.Calculate(negative));
    }

    [Fact]
    public void ReversalAdjustmentUsesTheNegativeSettlementValue()
    {
        var calculator = new SettlementValueCalculator();
        var line = new RedemptionLine { UnitPriceSnapshot = 100m, Quantity = 1 };

        Assert.Equal(-100m, -calculator.Calculate(line));
    }

    [Fact]
    public void ReversedRedemptionsAreExcludedFromNewSettlementPeriod()
    {
        UtcPeriod period = new(
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero));
        DateTimeOffset createdAt = new(2026, 1, 15, 0, 0, 0, TimeSpan.Zero);

        Assert.True(SettlementPeriodPolicy.IncludesRedemption(
            RedemptionStatus.Completed,
            createdAt,
            period));
        Assert.False(SettlementPeriodPolicy.IncludesRedemption(
            RedemptionStatus.Reversed,
            createdAt,
            period));
    }

    [Fact]
    public void SettlementPeriodsOverlapOnlyWhenHalfOpenRangesIntersect()
    {
        UtcPeriod january = new(
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero));
        UtcPeriod overlapping = new(
            new DateTimeOffset(2026, 1, 31, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero));
        UtcPeriod february = new(
            new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero));

        Assert.True(SettlementPeriodPolicy.Overlaps(january, overlapping));
        Assert.False(SettlementPeriodPolicy.Overlaps(january, february));
    }

    [Fact]
    public void InclusiveCairoDatesResolveToUtcHalfOpenInterval()
    {
        UtcPeriod period = CairoPeriodResolver.ResolveInclusiveDates(
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 1, 31));

        Assert.Equal(
            new DateTimeOffset(2025, 12, 31, 22, 0, 0, TimeSpan.Zero),
            period.Start);
        Assert.Equal(
            new DateTimeOffset(2026, 1, 31, 22, 0, 0, TimeSpan.Zero),
            period.End);
    }
}
