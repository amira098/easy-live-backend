using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Features.Settlements;

namespace MoneyGrowth.Api.Features.AdminDashboard;

public readonly record struct ReportDateRange(DateOnly From, DateOnly To, UtcPeriod UtcPeriod)
{
    public static ReportDateRange Resolve(
        DateOnly? from,
        DateOnly? to,
        TimeProvider timeProvider,
        int defaultDays = 30)
    {
        if (from.HasValue != to.HasValue)
        {
            throw InvalidRange("Both from and to must be provided together.");
        }

        DateOnly selectedTo = to ?? CairoPeriodResolver.CairoDate(timeProvider.GetUtcNow());
        DateOnly selectedFrom = from ?? selectedTo.AddDays(-(defaultDays - 1));
        if (selectedTo < selectedFrom || selectedTo == DateOnly.MaxValue)
        {
            throw InvalidRange("to must be on or after from and cannot be the maximum date.");
        }

        try
        {
            return new ReportDateRange(
                selectedFrom,
                selectedTo,
                CairoPeriodResolver.ResolveInclusiveDates(selectedFrom, selectedTo));
        }
        catch (ArgumentOutOfRangeException)
        {
            throw InvalidRange("The requested Cairo date range is invalid.");
        }
    }

    public static ReportDateRange? ResolveOptional(
        DateOnly? from,
        DateOnly? to,
        TimeProvider timeProvider)
    {
        if (from is null && to is null)
        {
            return null;
        }

        return Resolve(from, to, timeProvider);
    }

    private static AppException InvalidRange(string detail)
        => new(StatusCodes.Status400BadRequest, "Invalid date range", detail);
}
