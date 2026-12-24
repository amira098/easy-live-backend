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

    public static async Task AcquireAsync(
        AppDbContext db,
        Guid providerId,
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

        DbParameter resource = command.CreateParameter();
        resource.ParameterName = "@resource";
        resource.DbType = DbType.String;
        resource.Size = 255;
        resource.Value = $"settlement:{providerId:D}";
        command.Parameters.Add(resource);

        DbParameter timeout = command.CreateParameter();
        timeout.ParameterName = "@timeout";
        timeout.DbType = DbType.Int32;
        timeout.Value = LockTimeoutMilliseconds;
        command.Parameters.Add(timeout);

        int result = Convert.ToInt32(await command.ExecuteScalarAsync(ct));
        if (result < 0)
        {
            throw new ConflictException(
                "Settlement generation is already in progress for this provider.",
                "settlement_generation_conflict");
        }
    }
}
