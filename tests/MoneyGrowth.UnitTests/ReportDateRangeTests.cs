using MoneyGrowth.Api.Features.AdminDashboard;
using MoneyGrowth.Api.Features.Settlements;

namespace MoneyGrowth.UnitTests;

public sealed class ReportDateRangeTests
{
    [Fact]
    public void Resolve_UsesInclusiveCairoCalendarDatesAndExclusiveUtcEnd()
    {
        var from = new DateOnly(2026, 4, 23);
        var to = new DateOnly(2026, 4, 24);
        ReportDateRange range = ReportDateRange.Resolve(
            from,
            to,
            new FixedTimeProvider(new DateTimeOffset(2026, 4, 23, 12, 0, 0, TimeSpan.Zero)));

        Assert.Equal(from, range.From);
        Assert.Equal(to, range.To);
        Assert.Equal(from, CairoPeriodResolver.CairoDate(range.UtcPeriod.Start));
        Assert.Equal(to, CairoPeriodResolver.CairoDate(range.UtcPeriod.End.AddTicks(-1)));
        Assert.Equal(to.AddDays(1), CairoPeriodResolver.CairoDate(range.UtcPeriod.End));
    }

    [Fact]
    public void Resolve_DefaultsToThirtyInclusiveCairoDays()
    {
        var now = new DateTimeOffset(2026, 4, 23, 22, 30, 0, TimeSpan.Zero);
        DateOnly todayInCairo = CairoPeriodResolver.CairoDate(now);
        ReportDateRange range = ReportDateRange.Resolve(null, null, new FixedTimeProvider(now));

        Assert.Equal(todayInCairo.AddDays(-29), range.From);
        Assert.Equal(todayInCairo, range.To);
        Assert.Equal(
            CairoPeriodResolver.ResolveInclusiveDates(range.From, range.To),
            range.UtcPeriod);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
