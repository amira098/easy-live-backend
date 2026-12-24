namespace MoneyGrowth.Api.Features.Settlements;

public readonly record struct UtcPeriod(DateTimeOffset Start, DateTimeOffset End);

public static class CairoPeriodResolver
{
    private static readonly TimeZoneInfo CairoTimeZone =
        TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

    public static UtcPeriod ResolveInclusiveDates(DateOnly periodStart, DateOnly periodEnd)
    {
        if (periodEnd < periodStart || periodEnd == DateOnly.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(periodEnd),
                "The inclusive end date must be on or after the start date and cannot be the maximum date.");
        }

        return new UtcPeriod(
            StartOfDayUtc(periodStart),
            StartOfDayUtc(periodEnd.AddDays(1)));
    }

    public static UtcPeriod GetCalendarDays(DateOnly firstDay, int dayCount)
    {
        if (dayCount < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(dayCount));
        }

        return new UtcPeriod(
            StartOfDayUtc(firstDay),
            StartOfDayUtc(firstDay.AddDays(dayCount)));
    }

    public static DateOnly CairoDate(DateTimeOffset instant)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, CairoTimeZone).DateTime);

    private static DateTimeOffset StartOfDayUtc(DateOnly date)
    {
        DateTime local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        while (CairoTimeZone.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        TimeSpan offset = CairoTimeZone.IsAmbiguousTime(local)
            ? CairoTimeZone.GetAmbiguousTimeOffsets(local).Max()
            : CairoTimeZone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}
