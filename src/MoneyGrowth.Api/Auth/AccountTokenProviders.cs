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

public sealed class PasswordResetTokenProvider
    : DataProtectorTokenProvider<AppUser>
{
    public PasswordResetTokenProvider(
        IDataProtectionProvider dataProtectionProvider,
        IOptions<PasswordResetTokenProviderOptions> options,
        ILogger<DataProtectorTokenProvider<AppUser>> logger)
        : base(
            dataProtectionProvider,
            Microsoft.Extensions.Options.Options.Create<DataProtectionTokenProviderOptions>(options.Value),
            logger)
    {
    }
}
