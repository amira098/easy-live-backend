using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Common.DatabaseCommands;

internal static class SqlServerApplicationLock
{
    private const int LockTimeoutMilliseconds = 5_000;

    /// <summary>
    /// Takes an exclusive lock on <paramref name="resource"/> (at most 255 characters) that the current transaction
    /// holds until it commits or rolls back. Does nothing on other database providers.
    /// </summary>
    /// <param name="createLockFailure">Creates the exception to throw when the lock is not granted in time.</param>
    public static async Task AcquireAsync(
        AppDbContext db,
        string resource,
        Func<AppException> createLockFailure,
        CancellationToken ct)
    {
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer")
        {
            return;
        }

        DbConnection connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(ct);
        }

        await using DbCommand command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandTimeout = 10;
        command.CommandText =
            """
            DECLARE @result int;
            EXEC @result = sp_getapplock
                @Resource = @resource,
                @LockMode = 'Exclusive',
                @LockOwner = 'Transaction',
                @LockTimeout = @timeout;
            SELECT @result;
            """;

        DbParameter resourceParameter = command.CreateParameter();
        resourceParameter.ParameterName = "@resource";
        resourceParameter.DbType = DbType.String;
        resourceParameter.Size = 255;
        resourceParameter.Value = resource;
        command.Parameters.Add(resourceParameter);

        DbParameter timeout = command.CreateParameter();
        timeout.ParameterName = "@timeout";
        timeout.DbType = DbType.Int32;
        timeout.Value = LockTimeoutMilliseconds;
        command.Parameters.Add(timeout);

        int result = Convert.ToInt32(await command.ExecuteScalarAsync(ct));
        if (result < 0)
        {
            throw createLockFailure();
        }
    }
}
