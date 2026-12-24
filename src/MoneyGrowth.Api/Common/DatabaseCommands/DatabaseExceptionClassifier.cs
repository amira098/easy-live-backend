using System.Data.Common;
using Microsoft.Data.SqlClient;

namespace MoneyGrowth.Api.Common.DatabaseCommands;

internal static class DatabaseExceptionClassifier
{
    public static bool IsTransientOrConflict(Exception exception)
        => IsDeadlock(exception) ||
            IsUniqueViolation(exception) ||
            IsSnapshotConflict(exception) ||
            HasSqliteConflict(exception);

    public static bool IsDeadlock(Exception exception)
        => GetSqlErrorNumber(exception) == 1205;

    public static bool IsUniqueViolation(Exception exception)
        => GetSqlErrorNumber(exception) is 2601 or 2627 ||
            HasSqliteUniqueViolation(exception);

    public static bool IsSnapshotConflict(Exception exception)
        => GetSqlErrorNumber(exception) is 3960 or 3961;

    public static int? GetSqlErrorNumber(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sqlException)
            {
                return sqlException.Number;
            }
        }

        return null;
    }

    private static bool HasSqliteConflict(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbException databaseException &&
                databaseException.ErrorCode is 5 or 6)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasSqliteUniqueViolation(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current.GetType().FullName == "Microsoft.Data.Sqlite.SqliteException" &&
                current.Message.Contains(
                    "UNIQUE constraint failed",
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
