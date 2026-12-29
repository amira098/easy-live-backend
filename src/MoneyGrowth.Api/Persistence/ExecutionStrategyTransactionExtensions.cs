using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace MoneyGrowth.Api.Persistence;

public static class ExecutionStrategyTransactionExtensions
{
    public static Task<TResult> ExecuteInExecutionStrategyTransactionAsync<TResult>(
        this AppDbContext db,
        Func<Task<TResult>> operation,
        CancellationToken cancellationToken,
        IsolationLevel? isolationLevel = null)
    {
        IExecutionStrategy strategy = db.Database.CreateExecutionStrategy();
        return strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = isolationLevel is { } level
                ? await db.Database.BeginTransactionAsync(level, cancellationToken)
                : await db.Database.BeginTransactionAsync(cancellationToken);
            TResult result = await operation();
            await transaction.CommitAsync(cancellationToken);
            return result;
        });
    }

    public static async Task ExecuteInExecutionStrategyTransactionAsync(
        this AppDbContext db,
        Func<Task> operation,
        CancellationToken cancellationToken,
        IsolationLevel? isolationLevel = null)
    {
        await db.ExecuteInExecutionStrategyTransactionAsync(
            async () =>
            {
                await operation();
                return true;
            },
            cancellationToken,
            isolationLevel);
    }
}
