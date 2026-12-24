using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.Notifications;

public sealed class DeviceTokenService(
    AppDbContext db,
    TimeProvider timeProvider,
    ILogger<DeviceTokenService> logger) : IDeviceTokenService
{
    public async Task RegisterAsync(Guid userId, RegisterDeviceRequest request, CancellationToken ct)
    {
        string tokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.Token)));
        bool transferred = false;
        IExecutionStrategy strategy = db.Database.CreateExecutionStrategy();

        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                transferred = await strategy.ExecuteAsync(async () =>
                {
                    db.ChangeTracker.Clear();
                    await using IDbContextTransaction transaction =
                        await db.Database.BeginTransactionAsync(ct);

                    DateTimeOffset now = timeProvider.GetUtcNow();
                    DeviceToken? device = await db.DeviceTokens
                        .FirstOrDefaultAsync(item => item.TokenHash == tokenHash, ct);

                    if (device is null)
                    {
                        db.DeviceTokens.Add(new DeviceToken
                        {
                            UserId = userId,
                            Token = request.Token,
                            TokenHash = tokenHash,
                            Platform = request.Platform,
                            LastSeenAt = now,
                            IsActive = true,
                            CreatedAt = now
                        });
                    }
                    else
                    {
                        transferred = device.UserId != userId;
                        device.UserId = userId;
                        device.Token = request.Token;
                        device.TokenHash = tokenHash;
                        device.Platform = request.Platform;
                        device.LastSeenAt = now;
                        device.IsActive = true;
                    }

                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);
                    return transferred;
                });

                if (transferred)
                {
                    logger.LogInformation("Transferred {DeviceTokenTransferCount} device token binding(s).", 1);
                }

                return;
            }
            catch (DbUpdateException exception) when (
                attempt == 0 && DatabaseConstraintErrors.IsUniqueViolation(exception))
            {
                db.ChangeTracker.Clear();
            }
        }

        throw new InvalidOperationException("The device token could not be registered after a uniqueness conflict.");
    }

    public async Task DeactivateAsync(Guid userId, string token, CancellationToken ct)
    {
        string tokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        await db.DeviceTokens
            .Where(device => device.UserId == userId && device.TokenHash == tokenHash && device.IsActive)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(device => device.IsActive, false),
                ct);
    }
}

internal static class DatabaseConstraintErrors
{
    public static bool IsUniqueViolation(DbUpdateException exception)
    {
        for (Exception? inner = exception; inner is not null; inner = inner.InnerException)
        {
            if (inner is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
            {
                return true;
            }

            if (inner.GetType().FullName == "Microsoft.Data.Sqlite.SqliteException" &&
                inner.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
