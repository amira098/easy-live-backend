using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace MoneyGrowth.Api.Persistence;

/// <summary>
/// Stores an instant as its UTC ticks. SQLite has no date type, so EF refuses to compare or sort
/// <see cref="DateTimeOffset"/> there; as numbers they work in the same queries that run on SQL Server.
/// </summary>
public sealed class DateTimeOffsetToUtcTicksConverter() : ValueConverter<DateTimeOffset, long>(
    value => value.UtcTicks,
    ticks => new DateTimeOffset(ticks, TimeSpan.Zero));
