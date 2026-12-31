using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Features.Settlements;

namespace MoneyGrowth.Api.Persistence;

/// <summary>
/// One Cairo calendar day as a half-open UTC period. It has no table; <see cref="CairoDayQueries.CairoDays"/> passes
/// the days in as a parameter.
/// </summary>
public sealed class CairoDay
{
    public DateTimeOffset Start { get; init; }
    public DateTimeOffset End { get; init; }
}

/// <summary>A row together with the start of the Cairo day it belongs to.</summary>
public sealed class CairoDayRow<T>
{
    public DateTimeOffset DayStart { get; init; }
    public required T Row { get; init; }
}

public static class CairoDayQueries
{
    /// <summary>
    /// The Cairo days from <paramref name="from"/> to <paramref name="to"/>, inclusive, as rows to join with.
    /// Daylight saving makes a Cairo day 23 to 25 hours long, so the periods come from
    /// <see cref="CairoPeriodResolver"/> and not from date arithmetic in the database.
    /// </summary>
    public static IQueryable<CairoDay> CairoDays(this AppDbContext db, DateOnly from, DateOnly to)
    {
        IEnumerable<UtcPeriod> days = Enumerable
            .Range(0, to.DayNumber - from.DayNumber + 1)
            .Select(offset => CairoPeriodResolver.GetCalendarDays(from.AddDays(offset), 1));
        if (db.IsSqlite)
        {
            string ticks = JsonSerializer.Serialize(days.Select(day => new
            {
                Start = day.Start.UtcTicks,
                End = day.End.UtcTicks
            }));
            return db.Set<CairoDay>().FromSqlInterpolated(
                $"""
                SELECT json_extract(value, '$.Start') AS "Start", json_extract(value, '$.End') AS "End"
                FROM json_each({ticks})
                """);
        }

        string instants = JsonSerializer.Serialize(days);
        return db.Set<CairoDay>().FromSqlInterpolated(
            $"""
            SELECT [Start], [End]
            FROM OPENJSON({instants}) WITH ([Start] datetimeoffset, [End] datetimeoffset)
            """);
    }

    /// <summary>
    /// Joins every day with its rows. On SQL Server the TOP makes this a CROSS APPLY, so that it always looks up each
    /// day in an index. As a plain join it may start from the rows instead and parse the list of days again for every
    /// one of them, which takes seconds for a one-year report.
    /// </summary>
    public static IQueryable<CairoDayRow<T>> JoinRows<T>(
        this IQueryable<CairoDay> days,
        AppDbContext db,
        Expression<Func<CairoDay, IEnumerable<T>>> rowsOfDay)
        where T : class
    {
        // SQLite has no CROSS APPLY.
        if (!db.IsSqlite)
        {
            rowsOfDay = Expression.Lambda<Func<CairoDay, IEnumerable<T>>>(
                Expression.Call(
                    typeof(Queryable),
                    nameof(Queryable.Take),
                    [typeof(T)],
                    rowsOfDay.Body,
                    Expression.Constant(int.MaxValue)),
                rowsOfDay.Parameters);
        }

        return days.SelectMany(rowsOfDay, (day, row) => new CairoDayRow<T> { DayStart = day.Start, Row = row });
    }
}
