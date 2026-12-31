using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.AdminDashboard;
using MoneyGrowth.Api.Features.Catalog;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

public sealed class AccountSecurityTests
{
    private const string Password = "Passw0rdOK";
    private const string NewPassword = "ChangedP4ss";

    [Fact]
    public async Task PasswordChangeRequired_BlocksEveryRegisteredAuthenticatedRoute()
    {
        using var factory = new ApiFactory();
        string email = NewEmail();
        await CreateUserAsync(factory, email, Password, mustChangePassword: true);
        using HttpClient client = factory.CreateClient();
        AuthResponse tokens = await LoginAsync(client, email, Password);

        EndpointDataSource endpointSource =
            factory.Services.GetRequiredService<EndpointDataSource>();
        int authenticatedRouteCount = 0;
        foreach (Endpoint endpoint in endpointSource.Endpoints)
        {
            if (endpoint is not RouteEndpoint route ||
                route.Metadata.GetMetadata<IAllowAnonymous>() is not null ||
                route.Metadata.GetMetadata<HttpMethodMetadata>() is null ||
                route.RoutePattern.RawText is not { } raw ||
                !raw.StartsWith("/api", StringComparison.Ordinal))
            {
                continue;
            }

            if (IsAllowedPasswordChangeRoute(raw))
            {
                continue;
            }

            authenticatedRouteCount++;
            string path = Regex.Replace(
                raw,
                @"\{[^}]+\}",
                match => match.Value.Contains(":guid", StringComparison.Ordinal)
                    ? Guid.Empty.ToString()
                    : "test");
            string method = route.Metadata.GetMetadata<HttpMethodMetadata>()!
                .HttpMethods.First(method => method != HttpMethods.Head);

            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
            HttpResponseMessage response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(
                "PasswordChangeRequired",
                problem.GetProperty("code").GetString());
        }

        Assert.True(authenticatedRouteCount > 0);
    }

    [Fact]
    public async Task ChangePassword_ClearsFlagRevokesTokensAndIssuesFreshPair()
    {
        using var factory = new ApiFactory();
        string email = NewEmail();
        await CreateUserAsync(factory, email, Password, mustChangePassword: true);
        using HttpClient client = factory.CreateClient();
        AuthResponse original = await LoginAsync(client, email, Password);

        using var changeRequest = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/auth/change-password");
        changeRequest.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", original.AccessToken);
        changeRequest.Content = JsonContent.Create(
            new ChangePasswordRequest(Password, NewPassword));
        HttpResponseMessage changed = await client.SendAsync(changeRequest);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        AuthResponse fresh = await ReadAuthAsync(changed);

        Assert.Equal(
            HttpStatusCode.OK,
            (await SendMeAsync(client, fresh.AccessToken)).StatusCode);
        UserResponse user = await (await SendMeAsync(client, fresh.AccessToken))
            .Content.ReadFromJsonAsync<UserResponse>() ?? throw new InvalidOperationException();
        Assert.False(user.MustChangePassword);

        HttpResponseMessage newRefresh = await client.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshRequest(fresh.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, newRefresh.StatusCode);

        HttpResponseMessage oldRefresh = await client.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshRequest(original.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, oldRefresh.StatusCode);
    }

    [Fact]
    public async Task ChangePassword_FailedCurrentPasswordAttemptsCountTowardLockout()
    {
        using var factory = new ApiFactory();
        factory.ConfigureTestSettings(accountSecurityPermitLimit: 100);
        string email = NewEmail();
        AppUser createdUser = await CreateUserAsync(factory, email, Password, mustChangePassword: true);
        using HttpClient client = factory.CreateClient();
        AuthResponse tokens = await LoginAsync(client, email, Password);

        for (int attempt = 0; attempt < 5; attempt++)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                "/api/auth/change-password");
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
            request.Content = JsonContent.Create(
                new ChangePasswordRequest("WrongPassw0rd", NewPassword));
            HttpResponseMessage response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            UserManager<AppUser> users =
                scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            AppUser persisted = await users.FindByIdAsync(createdUser.Id.ToString())
                ?? throw new InvalidOperationException();
            Assert.True(persisted.LockoutEnabled);
            Assert.True(await users.IsLockedOutAsync(persisted));
        }

        HttpResponseMessage login = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(email, Password));
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
    }

    [Fact]
    public async Task ForgotPassword_SameResponseForExistingUnknownAndDisabled()
    {
        var sender = new CapturingEmailSender();
        var rateLimiter = new CapturingAccountSecurityRateLimiter();
        var authDelay = new CapturingAuthDelay();
        using var factory = new ApiFactory();
        factory.ConfigureTestSettings(
            passwordResetEnabled: true,
            emailSender: sender,
            accountSecurityRateLimiter: rateLimiter,
            authDelay: authDelay,
            timeProvider: new FrozenElapsedTimeProvider(),
            authPermitLimit: 1000,
            accountSecurityPermitLimit: 1000);
        string existingEmail = NewEmail();
        string unknownEmail = NewEmail();
        string disabledEmail = NewEmail();
        await CreateUserAsync(factory, existingEmail, Password);
        await CreateUserAsync(factory, disabledEmail, Password, isActive: false);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage existing = await PostForgotAsync(client, existingEmail);
        using HttpResponseMessage unknown = await PostForgotAsync(client, unknownEmail);
        using HttpResponseMessage disabled = await PostForgotAsync(client, disabledEmail);

        Assert.Equal(HttpStatusCode.NoContent, existing.StatusCode);
        Assert.Equal(existing.StatusCode, unknown.StatusCode);
        Assert.Equal(existing.StatusCode, disabled.StatusCode);
        string existingBody = await existing.Content.ReadAsStringAsync();
        Assert.Equal(existingBody, await unknown.Content.ReadAsStringAsync());
        Assert.Equal(existingBody, await disabled.Content.ReadAsStringAsync());
        Assert.All(
            new[] { existing, unknown, disabled },
            response => Assert.True(response.Headers.Contains("X-Correlation-Id")));
        Assert.Equal(GetRelevantHeaders(existing), GetRelevantHeaders(unknown));
        Assert.Equal(GetRelevantHeaders(existing), GetRelevantHeaders(disabled));
        Assert.Equal(
            new[]
            {
                $"email:{existingEmail.Trim().ToLowerInvariant()}",
                $"email:{unknownEmail.Trim().ToLowerInvariant()}",
                $"email:{disabledEmail.Trim().ToLowerInvariant()}"
            },
            rateLimiter.Keys);
        Assert.Equal(3, authDelay.RequestedDelays.Count);
        Assert.All(authDelay.RequestedDelays, delay => Assert.Equal(TimeSpan.FromSeconds(1), delay));
        EmailMessage capturedEmail = Assert.Single(sender.Messages);
        Assert.Equal(existingEmail, capturedEmail.ToEmail);
    }

    [Fact]
    public async Task ResetPassword_TokenIsSingleUseAndClearsForcedChange()
    {
        var sender = new CapturingEmailSender();
        using var factory = new ApiFactory();
        factory.ConfigureTestSettings(
            passwordResetEnabled: true,
            emailSender: sender,
            authPermitLimit: 1000,
            accountSecurityPermitLimit: 1000);
        string email = NewEmail();
        await CreateUserAsync(factory, email, Password, mustChangePassword: true);
        using HttpClient client = factory.CreateClient();

        await client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new ForgotPasswordRequest(email));
        EmailMessage resetEmail = Assert.Single(sender.Messages);
        string token = ExtractToken(resetEmail.TextBody);

        HttpResponseMessage reset = await client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new ResetPasswordRequest(email, token, NewPassword));
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        HttpResponseMessage reused = await client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new ResetPasswordRequest(email, token, "AnotherP4ss"));
        Assert.Equal(HttpStatusCode.BadRequest, reused.StatusCode);

        AuthResponse tokens = await LoginAsync(client, email, NewPassword);
        UserResponse user = await (await SendMeAsync(client, tokens.AccessToken))
            .Content.ReadFromJsonAsync<UserResponse>() ?? throw new InvalidOperationException();
        Assert.False(user.MustChangePassword);
    }

    [Fact]
    public async Task ConfirmationSetting_RequiredBlocksLoginUntilConfirmed()
    {
        using var requiredFactory = new ApiFactory();
        requiredFactory.ConfigureTestSettings(requireConfirmedEmail: true);
        string requiredEmail = NewEmail();
        await CreateUserAsync(
            requiredFactory,
            requiredEmail,
            Password,
            emailConfirmed: false);
        using HttpClient requiredClient = requiredFactory.CreateClient();

        HttpResponseMessage blocked = await requiredClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(requiredEmail, Password));
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        JsonElement blockedProblem =
            await blocked.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("EmailNotConfirmed", blockedProblem.GetProperty("code").GetString());

        using IServiceScope requiredScope = requiredFactory.Services.CreateScope();
        UserManager<AppUser> requiredUsers =
            requiredScope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        AppUser requiredUser = await requiredUsers.FindByEmailAsync(requiredEmail)
            ?? throw new InvalidOperationException();
        string token = await requiredUsers.GenerateEmailConfirmationTokenAsync(requiredUser);
        HttpResponseMessage confirmed = await requiredClient.PostAsJsonAsync(
            "/api/auth/confirm-email",
            new ConfirmEmailRequest(requiredUser.Id, token));
        Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await requiredClient.PostAsJsonAsync(
                "/api/auth/login",
                new LoginRequest(requiredEmail, Password))).StatusCode);

        using var optionalFactory = new ApiFactory();
        optionalFactory.ConfigureTestSettings(requireConfirmedEmail: false);
        string optionalEmail = NewEmail();
        await CreateUserAsync(
            optionalFactory,
            optionalEmail,
            Password,
            emailConfirmed: false);
        using HttpClient optionalClient = optionalFactory.CreateClient();
        Assert.Equal(
            HttpStatusCode.OK,
            (await optionalClient.PostAsJsonAsync(
                "/api/auth/login",
                new LoginRequest(optionalEmail, Password))).StatusCode);
    }

    [Fact]
    public async Task ResendConfirmation_RateLimitedPerEmail()
    {
        using var factory = new ApiFactory();
        factory.ConfigureTestSettings(
            authPermitLimit: 1000,
            accountSecurityPermitLimit: 1);
        using HttpClient client = factory.CreateClient();
        var request = new ResendConfirmationRequest(NewEmail());

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await client.PostAsJsonAsync("/api/auth/resend-confirmation", request))
                .StatusCode);
        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            (await client.PostAsJsonAsync("/api/auth/resend-confirmation", request))
                .StatusCode);
    }

    [Fact]
    public async Task ResetPassword_ExpiredTokenIsRejected()
    {
        TimeSpan tokenLifespan = TimeSpan.FromMinutes(5);
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var sender = new CapturingEmailSender();
        using var factory = new ApiFactory();
        factory.ConfigureTestSettings(
            timeProvider: clock,
            authDelay: new CapturingAuthDelay(),
            passwordResetEnabled: true,
            emailSender: sender,
            authPermitLimit: 1000,
            accountSecurityPermitLimit: 1000,
            passwordResetTokenLifespan: tokenLifespan);
        string email = NewEmail();
        await CreateUserAsync(factory, email, Password);
        using HttpClient client = factory.CreateClient();

        await client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new ForgotPasswordRequest(email));
        string token = ExtractToken(Assert.Single(sender.Messages).TextBody);
        clock.Advance(tokenLifespan + TimeSpan.FromSeconds(1));

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new ResetPasswordRequest(email, token, NewPassword));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AssigningExistingStaffUser_DoesNotChangePasswordOrForcedChangeFlag()
    {
        using var factory = new ApiFactory();
        string adminEmail = NewEmail();
        await CreateAdminAsync(factory, adminEmail);
        AppUser staffUser = await CreateUserAsync(
            factory,
            NewEmail(),
            Password,
            mustChangePassword: true);
        string initialPasswordHash = staffUser.PasswordHash
            ?? throw new InvalidOperationException();
        Guid branchId;
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var category = new Category { Name = $"Category-{Guid.NewGuid():N}", NameAr = "تصنيف" };
            db.Categories.Add(category);
            var provider = new Provider
            {
                CategoryId = category.Id,
                Name = $"Provider-{Guid.NewGuid():N}",
                OwnerUserId = staffUser.Id
            };
            db.Providers.Add(provider);
            var branch = new Branch
            {
                ProviderId = provider.Id,
                Name = "Staff branch",
                Address = "Test address"
            };
            db.Branches.Add(branch);
            await db.SaveChangesAsync();
            branchId = branch.Id;
        }

        using HttpClient client = factory.CreateClient();
        AuthResponse adminTokens = await LoginAsync(client, adminEmail, Password);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/staff");
        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", adminTokens.AccessToken);
        request.Content = JsonContent.Create(
            new AssignStaffRequest(staffUser.Id, branchId, StaffRole.Cashier));
        HttpResponseMessage assigned = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, assigned.StatusCode);

        using IServiceScope verificationScope = factory.Services.CreateScope();
        UserManager<AppUser> users =
            verificationScope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        AppUser persisted = await users.FindByIdAsync(staffUser.Id.ToString())
            ?? throw new InvalidOperationException();
        Assert.Equal(initialPasswordHash, persisted.PasswordHash);
        Assert.True(persisted.MustChangePassword);
    }

    [Fact]
    public async Task TemporaryPassword_IsAbsentFromLogsAndAuditDetails()
    {
        var loggerProvider = new CapturingLoggerProvider();
        using var factory = new ApiFactory();
        factory.ConfigureTestSettings(loggerProvider: loggerProvider);
        string adminEmail = NewEmail();
        await CreateAdminAsync(factory, adminEmail);
        string targetEmail = NewEmail();
        AppUser target = await CreateUserAsync(factory, targetEmail, Password);
        string originalPasswordHash = target.PasswordHash
            ?? throw new InvalidOperationException();
        using HttpClient client = factory.CreateClient();
        AuthResponse adminTokens = await LoginAsync(client, adminEmail, Password);
        AuthResponse targetTokens = await LoginAsync(client, targetEmail, Password);

        using var resetRequest = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/admin/users/{target.Id}/reset-password");
        resetRequest.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", adminTokens.AccessToken);
        HttpResponseMessage reset = await client.SendAsync(resetRequest);
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        ResetUserPasswordResponse response =
            await reset.Content.ReadFromJsonAsync<ResetUserPasswordResponse>()
            ?? throw new InvalidOperationException();

        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        string details = await db.AdminAuditLogs
            .AsNoTracking()
            .Where(log => log.Action == "UserPasswordReset")
            .Select(log => log.DetailsJson)
            .SingleAsync();
        Assert.DoesNotContain(response.TemporaryPassword, details, StringComparison.Ordinal);
        Assert.NotEmpty(loggerProvider.Messages);
        Assert.DoesNotContain(
            loggerProvider.Messages,
            message => message.Contains(response.TemporaryPassword, StringComparison.Ordinal));

        HttpResponseMessage oldRefresh = await client.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshRequest(targetTokens.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, oldRefresh.StatusCode);

        using IServiceScope userScope = factory.Services.CreateScope();
        UserManager<AppUser> users =
            userScope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        AppUser persisted = await users.FindByIdAsync(target.Id.ToString())
            ?? throw new InvalidOperationException();
        Assert.NotEqual(originalPasswordHash, persisted.PasswordHash);
        Assert.True(persisted.MustChangePassword);
    }

    [Fact]
    public async Task Login_UnknownEmailAndWrongPasswordHaveIdenticalErrors()
    {
        using var factory = new ApiFactory();
        string email = NewEmail();
        await CreateUserAsync(factory, email, Password);
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage wrong = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(email, "WrongPassw0rd"));
        HttpResponseMessage unknown = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(NewEmail(), Password));

        JsonElement wrongProblem = await wrong.Content.ReadFromJsonAsync<JsonElement>();
        JsonElement unknownProblem = await unknown.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(wrongProblem.GetProperty("title").GetString(),
            unknownProblem.GetProperty("title").GetString());
        Assert.Equal(wrongProblem.GetProperty("detail").GetString(),
            unknownProblem.GetProperty("detail").GetString());
    }

    private static async Task<HttpResponseMessage> PostForgotAsync(
        HttpClient client,
        string email)
    {
        return await client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new ForgotPasswordRequest(email));
    }

    private static string[] GetRelevantHeaders(HttpResponseMessage response)
        => response.Headers
            .Concat(response.Content.Headers)
            .Where(header =>
                !string.Equals(header.Key, "Date", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(header.Key, "X-Correlation-Id", StringComparison.OrdinalIgnoreCase))
            .SelectMany(header => header.Value.Select(value => $"{header.Key}:{value}"))
            .OrderBy(header => header, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static async Task<HttpResponseMessage> SendMeAsync(
        HttpClient client,
        string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
        return await client.SendAsync(request);
    }

    private static async Task<AuthResponse> LoginAsync(
        HttpClient client,
        string email,
        string password)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(email, password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAuthAsync(response);
    }

    private static async Task<AuthResponse> ReadAuthAsync(HttpResponseMessage response)
        => await response.Content.ReadFromJsonAsync<AuthResponse>()
            ?? throw new InvalidOperationException();

    private static async Task<AppUser> CreateUserAsync(
        ApiFactory factory,
        string email,
        string password,
        bool mustChangePassword = false,
        bool isActive = true,
        bool emailConfirmed = true)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AppUser> users =
            scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = emailConfirmed,
            IsActive = isActive,
            MustChangePassword = mustChangePassword,
            LockoutEnabled = true
        };
        IdentityResult created = await users.CreateAsync(user, password);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
        IdentityResult role = await users.AddToRoleAsync(user, Roles.User);
        Assert.True(role.Succeeded, string.Join("; ", role.Errors.Select(e => e.Description)));
        return user;
    }

    private static async Task CreateAdminAsync(ApiFactory factory, string email)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AppUser> users =
            scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var admin = new AppUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true
        };
        IdentityResult created = await users.CreateAsync(admin, Password);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
        IdentityResult roles = await users.AddToRolesAsync(admin, [Roles.Admin, Roles.User]);
        Assert.True(roles.Succeeded, string.Join("; ", roles.Errors.Select(e => e.Description)));
    }

    private static bool IsAllowedPasswordChangeRoute(string raw)
        => raw.Equals("/api/auth/me", StringComparison.OrdinalIgnoreCase) ||
            raw.Equals("/api/auth/change-password", StringComparison.OrdinalIgnoreCase);

    private static string ExtractToken(string textBody)
    {
        string url = textBody.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Single(part => part.StartsWith("https://", StringComparison.Ordinal));
        Uri uri = new(url);
        string tokenQuery = uri.Query
            .TrimStart('?')
            .Split('&')
            .Single(part => part.StartsWith("token=", StringComparison.Ordinal))
            .Substring("token=".Length);
        return Uri.UnescapeDataString(tokenQuery);
    }

    private static string NewEmail() => $"security-{Guid.NewGuid():N}@example.com";

    private sealed class CapturingAccountSecurityRateLimiter : IAccountSecurityRateLimiter
    {
        public List<string> Keys { get; } = [];

        public bool TryAcquire(string key)
        {
            Keys.Add(key);
            return true;
        }
    }

    private sealed class CapturingAuthDelay : IAuthDelay
    {
        public List<TimeSpan> RequestedDelays { get; } = [];

        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
        {
            RequestedDelays.Add(delay);
            return Task.CompletedTask;
        }
    }

    private sealed class FrozenElapsedTimeProvider : TimeProvider
    {
        public override long GetTimestamp() => 0;
    }

    private sealed class CapturingEmailSender : IEmailSender
    {
        public ConcurrentQueue<EmailMessage> Messages { get; } = new();

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            Messages.Enqueue(message);
            return Task.CompletedTask;
        }
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(Messages);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(ConcurrentQueue<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
                => messages.Enqueue(formatter(state, exception));
        }
    }
}
