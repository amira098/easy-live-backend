using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Auth;

public sealed class EmailConfirmationTokenProviderOptions : DataProtectionTokenProviderOptions
{
    public EmailConfirmationTokenProviderOptions()
    {
        TokenLifespan = TimeSpan.FromHours(24);
    }
}

public sealed class PasswordResetTokenProviderOptions : DataProtectionTokenProviderOptions
{
    public PasswordResetTokenProviderOptions()
    {
        TokenLifespan = TimeSpan.FromHours(1);
    }
}

public sealed class EmailConfirmationTokenProvider
    : DataProtectorTokenProvider<AppUser>
{
    public EmailConfirmationTokenProvider(
        IDataProtectionProvider dataProtectionProvider,
        IOptions<EmailConfirmationTokenProviderOptions> options,
        ILogger<DataProtectorTokenProvider<AppUser>> logger)
        : base(
            dataProtectionProvider,
            Microsoft.Extensions.Options.Options.Create<DataProtectionTokenProviderOptions>(options.Value),
            logger)
    {
    }
}

/// <summary>
/// The framework provider with one difference: tokens are stamped and expired by the injected
/// <see cref="TimeProvider"/>, because the base class always reads the system clock. The token format is the base
/// class's own.
/// </summary>
public sealed class PasswordResetTokenProvider
    : DataProtectorTokenProvider<AppUser>
{
    private readonly TimeProvider _timeProvider;

    public PasswordResetTokenProvider(
        IDataProtectionProvider dataProtectionProvider,
        IOptions<PasswordResetTokenProviderOptions> options,
        ILogger<DataProtectorTokenProvider<AppUser>> logger,
        TimeProvider timeProvider)
        : base(
            dataProtectionProvider,
            Microsoft.Extensions.Options.Options.Create<DataProtectionTokenProviderOptions>(options.Value),
            logger)
    {
        _timeProvider = timeProvider;
    }

    public override async Task<string> GenerateAsync(string purpose, UserManager<AppUser> manager, AppUser user)
    {
        string userId = await manager.GetUserIdAsync(user);
        string securityStamp = await manager.GetSecurityStampAsync(user);

        using var payload = new MemoryStream();
        using (var writer = new BinaryWriter(payload, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(_timeProvider.GetUtcNow().UtcTicks);
            writer.Write(userId);
            writer.Write(purpose);
            writer.Write(securityStamp);
        }

        return Convert.ToBase64String(Protector.Protect(payload.ToArray()));
    }

    public override async Task<bool> ValidateAsync(
        string purpose,
        string token,
        UserManager<AppUser> manager,
        AppUser user)
    {
        DateTimeOffset createdAt;
        string userId;
        string tokenPurpose;
        string securityStamp;
        try
        {
            using var payload = new MemoryStream(Protector.Unprotect(Convert.FromBase64String(token)));
            using var reader = new BinaryReader(payload, Encoding.UTF8);
            createdAt = new DateTimeOffset(reader.ReadInt64(), TimeSpan.Zero);
            userId = reader.ReadString();
            tokenPurpose = reader.ReadString();
            securityStamp = reader.ReadString();
            if (payload.Position != payload.Length)
            {
                return false;
            }
        }
        catch (Exception exception) when (
            exception is FormatException or CryptographicException or IOException or ArgumentException)
        {
            // Malformed, tampered with, or protected by another key.
            return false;
        }

        return createdAt + Options.TokenLifespan >= _timeProvider.GetUtcNow() &&
            userId == await manager.GetUserIdAsync(user) &&
            tokenPurpose == purpose &&
            securityStamp == await manager.GetSecurityStampAsync(user);
    }
}
