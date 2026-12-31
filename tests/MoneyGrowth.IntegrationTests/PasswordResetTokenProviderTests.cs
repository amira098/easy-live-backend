using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.IntegrationTests;

/// <summary>
/// <see cref="PasswordResetTokenProvider"/> replaces the framework's token code, so these tests hold it to the
/// unmodified base class. Every rejection first proves that the same token is otherwise accepted.
/// </summary>
public sealed class PasswordResetTokenProviderTests : IDisposable
{
    private const string Password = "Passw0rdOK";
    private const string Purpose = UserManager<AppUser>.ResetPasswordTokenPurpose;

    private readonly MutableTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private readonly ApiFactory _factory = new();
    private readonly IServiceScope _scope;
    private readonly UserManager<AppUser> _users;
    private readonly PasswordResetTokenProvider _ours;
    private readonly DataProtectorTokenProvider<AppUser> _framework;
    private readonly TimeSpan _lifespan;

    public PasswordResetTokenProviderTests()
    {
        _factory.ConfigureTestSettings(timeProvider: _clock);
        _scope = _factory.Services.CreateScope();
        IServiceProvider services = _scope.ServiceProvider;
        _users = services.GetRequiredService<UserManager<AppUser>>();
        _ours = services.GetRequiredService<PasswordResetTokenProvider>();

        PasswordResetTokenProviderOptions options =
            services.GetRequiredService<IOptions<PasswordResetTokenProviderOptions>>().Value;
        _lifespan = options.TokenLifespan;
        _framework = new DataProtectorTokenProvider<AppUser>(
            services.GetRequiredService<IDataProtectionProvider>(),
            Options.Create<DataProtectionTokenProviderOptions>(options),
            NullLogger<DataProtectorTokenProvider<AppUser>>.Instance);
    }

    [Fact]
    public async Task FrameworkToken_IsAcceptedByOurProvider()
    {
        AppUser user = await CreateUserAsync();
        string token = await _framework.GenerateAsync(Purpose, _users, user);

        Assert.True(await _ours.ValidateAsync(Purpose, token, _users, user));
    }

    [Fact]
    public async Task OurToken_IsAcceptedByTheFrameworkProvider()
    {
        AppUser user = await CreateUserAsync();
        string token = await _ours.GenerateAsync(Purpose, _users, user);

        Assert.True(await _framework.ValidateAsync(Purpose, token, _users, user));
    }

    [Fact]
    public async Task TamperedToken_IsRejected()
    {
        AppUser user = await CreateUserAsync();
        string token = await GenerateAcceptedTokenAsync(user);
        byte[] original = Convert.FromBase64String(token);

        for (int index = 0; index < original.Length; index++)
        {
            byte[] tampered = [.. original];
            tampered[index] ^= 0x01;
            Assert.False(
                await _ours.ValidateAsync(Purpose, Convert.ToBase64String(tampered), _users, user),
                $"A token with byte {index} changed was accepted.");
        }

        Assert.False(await _ours.ValidateAsync(Purpose, Convert.ToBase64String(original[..^1]), _users, user));
        Assert.False(await _ours.ValidateAsync(Purpose, "not a token", _users, user));
        Assert.False(await _ours.ValidateAsync(Purpose, string.Empty, _users, user));
    }

    [Fact]
    public async Task TokenForAnotherUser_IsRejected()
    {
        AppUser user = await CreateUserAsync();
        AppUser other = await CreateUserAsync();
        // Same stamp, so only the user id can cause the rejection.
        other.SecurityStamp = user.SecurityStamp;
        string token = await GenerateAcceptedTokenAsync(user);

        Assert.False(await _ours.ValidateAsync(Purpose, token, _users, other));
    }

    [Fact]
    public async Task TokenWithAnotherPurpose_IsRejected()
    {
        AppUser user = await CreateUserAsync();
        string token = await _ours.GenerateAsync("AnotherPurpose", _users, user);

        Assert.True(await _ours.ValidateAsync("AnotherPurpose", token, _users, user));
        Assert.False(await _ours.ValidateAsync(Purpose, token, _users, user));
    }

    [Fact]
    public async Task TokenIssuedBeforeAPasswordChange_IsRejected()
    {
        AppUser user = await CreateUserAsync();
        string token = await GenerateAcceptedTokenAsync(user);

        Assert.True((await _users.ChangePasswordAsync(user, Password, "ChangedP4ss")).Succeeded);

        Assert.False(await _ours.ValidateAsync(Purpose, token, _users, user));
    }

    [Fact]
    public async Task Token_IsAcceptedOneSecondBeforeExpiryAndRejectedOneSecondAfter()
    {
        AppUser user = await CreateUserAsync();
        string token = await GenerateAcceptedTokenAsync(user);
        DateTimeOffset expiresAt = _clock.GetUtcNow() + _lifespan;

        _clock.SetUtcNow(expiresAt - TimeSpan.FromSeconds(1));
        Assert.True(await _ours.ValidateAsync(Purpose, token, _users, user));

        _clock.SetUtcNow(expiresAt + TimeSpan.FromSeconds(1));
        Assert.False(await _ours.ValidateAsync(Purpose, token, _users, user));
    }

    public void Dispose()
    {
        _scope.Dispose();
        _factory.Dispose();
    }

    private async Task<string> GenerateAcceptedTokenAsync(AppUser user)
    {
        string token = await _ours.GenerateAsync(Purpose, _users, user);
        Assert.True(await _ours.ValidateAsync(Purpose, token, _users, user));
        return token;
    }

    private async Task<AppUser> CreateUserAsync()
    {
        string email = $"reset-token-{Guid.NewGuid():N}@example.com";
        var user = new AppUser { UserName = email, Email = email };
        Assert.True((await _users.CreateAsync(user, Password)).Succeeded);
        return user;
    }
}
