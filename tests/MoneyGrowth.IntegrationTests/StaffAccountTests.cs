using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Pagination;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.AdminDashboard;
using MoneyGrowth.Api.Features.Catalog;
using MoneyGrowth.Api.Features.Redemptions;
using MoneyGrowth.Api.Features.Staff;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

/// <summary>
/// Scenarios that write inside transactions run on SQLite and, with the <c>_OnSqlServer</c> suffix, on SQL Server.
/// </summary>
public sealed class StaffAccountTests
{
    private const string Password = "Passw0rdOK";
    private const string NewPassword = "ChangedP4ss";
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    [Fact]
    public async Task TemporaryPassword_IsReturnedOnceAndNeverLoggedOrStored()
    {
        var logs = new CapturingLoggerProvider();
        using var factory = new ApiFactory();
        factory.ConfigureTestSettings(loggerProvider: logs);
        await RunTemporaryPasswordScenarioAsync(factory, logs);
    }

    [SqlServerFact]
    public async Task TemporaryPassword_IsReturnedOnceAndNeverLoggedOrStored_OnSqlServer()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        var logs = new CapturingLoggerProvider();
        using var factory = new SqlServerApiFactory(database.ConnectionString, loggerProvider: logs);
        await RunTemporaryPasswordScenarioAsync(factory, logs);
    }

    [Fact]
    public async Task NewCashier_ChangesPasswordThenRedeemsForOwnBranchOnly()
    {
        using var factory = new ApiFactory();
        await RunNewCashierScenarioAsync(factory);
    }

    [SqlServerFact]
    public async Task NewCashier_ChangesPasswordThenRedeemsForOwnBranchOnly_OnSqlServer()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        using var factory = new SqlServerApiFactory(database.ConnectionString);
        await RunNewCashierScenarioAsync(factory);
    }

    [Fact]
    public async Task DisabledStaff_LoseRedemptionAndSessionsImmediately()
    {
        using var factory = new ApiFactory();
        await RunDisableScenarioAsync(factory);
    }

    [SqlServerFact]
    public async Task DisabledStaff_LoseRedemptionAndSessionsImmediately_OnSqlServer()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        using var factory = new SqlServerApiFactory(database.ConnectionString);
        await RunDisableScenarioAsync(factory);
    }

    [Fact]
    public async Task Provider_CannotTouchAnotherProvidersStaff()
    {
        using var factory = new ApiFactory();
        await RunIsolationScenarioAsync(factory);
    }

    [SqlServerFact]
    public async Task Provider_CannotTouchAnotherProvidersStaff_OnSqlServer()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        using var factory = new SqlServerApiFactory(database.ConnectionString);
        await RunIsolationScenarioAsync(factory);
    }

    [Fact]
    public async Task DuplicateEmail_ReturnsConflictAndCreatesNothing()
    {
        using var factory = new ApiFactory();
        await RunDuplicateEmailScenarioAsync(factory);
    }

    [SqlServerFact]
    public async Task DuplicateEmail_ReturnsConflictAndCreatesNothing_OnSqlServer()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        using var factory = new SqlServerApiFactory(database.ConnectionString);
        await RunDuplicateEmailScenarioAsync(factory);
    }

    [SqlServerFact]
    public async Task ParallelStaffCreation_SameEmailCreatesOneAccountAndDistinctEmailsAllSucceed()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        using var factory = new SqlServerApiFactory(database.ConnectionString);
        World world = await CreateWorldAsync(factory);
        using HttpClient admin = await LoginAsync(factory, world.AdminEmail);
        using HttpClient owner = await LoginAsync(factory, world.A.OwnerEmail);

        for (int iteration = 0; iteration < 3; iteration++)
        {
            string email = NewEmail();
            HttpResponseMessage[] responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(index =>
                index % 2 == 0
                    ? PostAsync(admin, AdminCreatePath(world.B.BranchId), Request(email))
                    : PostAsync(owner, ProviderCreatePath(world.A.BranchId), Request(email))));

            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
            foreach (HttpResponseMessage loser in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
            {
                await AssertProblemAsync(loser, HttpStatusCode.Conflict, "EmailAlreadyInUse");
            }

            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            AppUser user = await db.Users.SingleAsync(candidate => candidate.Email == email);
            Assert.Equal(1, await db.StaffMembers.CountAsync(member => member.UserId == user.Id));
        }

        HttpResponseMessage[] distinct = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ =>
            PostAsync(admin, AdminCreatePath(world.A.BranchId), Request(NewEmail()))));
        Assert.All(distinct, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
    }

    [SqlServerFact]
    public async Task ParallelStaffChanges_NeverFailWithServerErrorAndLeaveConsistentState()
    {
        await using SqlServerTestDatabase database = await SqlServerTestDatabase.CreateAsync();
        using var factory = new SqlServerApiFactory(database.ConnectionString);
        World world = await CreateWorldAsync(factory);
        using HttpClient owner = await LoginAsync(factory, world.A.OwnerEmail);
        StaffAccountCreatedResponse staff = await CreateAsync(
            owner, ProviderCreatePath(world.A.BranchId), Request(NewEmail()));

        string[] actions = ["disable", "enable", "reset-password"];
        HttpResponseMessage[] responses = await Task.WhenAll(Enumerable.Range(0, 12).Select(index =>
            PostAsync(owner, StaffPath(staff.StaffId, actions[index % actions.Length]))));

        Assert.All(responses, response => Assert.True(
            response.StatusCode is HttpStatusCode.OK or HttpStatusCode.NoContent or
                HttpStatusCode.Conflict or HttpStatusCode.ServiceUnavailable,
            $"Unexpected status: {response.StatusCode}"));

        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        StaffMember member = await db.StaffMembers.Include(item => item.User)
            .SingleAsync(item => item.Id == staff.StaffId);
        Assert.Equal(member.IsActive, member.User.IsActive);
        Assert.Equal(member.IsActive ? null : world.A.ProviderId, member.User.DisabledByProviderId);
    }

    [Fact]
    public async Task Provider_CannotUndoAnAdministratorsDisable()
    {
        using var factory = new ApiFactory();
        World world = await CreateWorldAsync(factory);
        using HttpClient admin = await LoginAsync(factory, world.AdminEmail);
        using HttpClient owner = await LoginAsync(factory, world.A.OwnerEmail);

        // The administrator disables the account first; the provider's disable and enable must not reopen it.
        StaffAccountCreatedResponse first = await CreateAsync(
            owner, ProviderCreatePath(world.A.BranchId), Request(NewEmail()));
        await AssertStatusAsync(HttpStatusCode.NoContent, AdminDisableAsync(first.UserId));
        await AssertStatusAsync(HttpStatusCode.NoContent, PostAsync(owner, StaffPath(first.StaffId, "disable")));
        await AssertProblemAsync(
            await PostAsync(owner, StaffPath(first.StaffId, "enable")),
            HttpStatusCode.Conflict,
            "StaffAccountDisabled");
        Assert.False((await GetUserAsync(factory, first.UserId)).IsActive);

        // The administrator confirms a disable that the provider had already made.
        StaffAccountCreatedResponse second = await CreateAsync(
            owner, ProviderCreatePath(world.A.BranchId), Request(NewEmail()));
        await AssertStatusAsync(HttpStatusCode.NoContent, PostAsync(owner, StaffPath(second.StaffId, "disable")));
        await AssertStatusAsync(HttpStatusCode.NoContent, AdminDisableAsync(second.UserId));
        await AssertProblemAsync(
            await PostAsync(owner, StaffPath(second.StaffId, "enable")),
            HttpStatusCode.Conflict,
            "StaffAccountDisabled");

        await AssertStatusAsync(
            HttpStatusCode.NoContent, PostAsync(admin, $"/api/admin/users/{second.UserId}/enable"));
        await AssertStatusAsync(HttpStatusCode.NoContent, PostAsync(owner, StaffPath(second.StaffId, "enable")));

        Task<HttpResponseMessage> AdminDisableAsync(Guid userId)
            => PostAsync(admin, $"/api/admin/users/{userId}/disable", new DisableUserRequest("Security check"));
    }

    [Fact]
    public async Task Provider_CannotTakeOverTheAccountOfAnAssignedCustomer()
    {
        using var factory = new ApiFactory();
        World world = await CreateWorldAsync(factory);
        using HttpClient admin = await LoginAsync(factory, world.AdminEmail);
        using HttpClient owner = await LoginAsync(factory, world.A.OwnerEmail);
        HttpResponseMessage assigned = await PostAsync(
            admin,
            "/api/admin/staff",
            new AssignStaffRequest(world.CustomerId, world.A.BranchId, StaffRole.Cashier));
        Guid staffId = (await ReadAsync<StaffMemberResponse>(assigned)).Id;
        (HttpClient customer, AuthResponse customerTokens) =
            await LoginWithTokensAsync(factory, world.CustomerEmail, Password);
        using HttpClient customerClient = customer;

        ProviderStaffResponse listed = Assert.Single((await GetStaffAsync(owner)).Items);
        Assert.False(listed.CanResetPassword);
        await AssertProblemAsync(
            await PostAsync(owner, StaffPath(staffId, "reset-password")),
            HttpStatusCode.Forbidden,
            "StaffAccountNotManaged");

        // Disabling ends the cashier work and the sessions, but the customer keeps their own account.
        await AssertStatusAsync(HttpStatusCode.NoContent, PostAsync(owner, StaffPath(staffId, "disable")));
        await AssertStatusAsync(
            HttpStatusCode.Forbidden,
            PostAsync(customer, "/api/provider/redemptions/scan", new RedemptionTokenRequest(new string('x', 43))));
        await AssertStatusAsync(
            HttpStatusCode.Unauthorized,
            PostAsync(customer, "/api/auth/refresh", new RefreshRequest(customerTokens.RefreshToken)));
        using HttpClient again = await LoginAsync(factory, world.CustomerEmail);
        Assert.Equal(HttpStatusCode.OK, (await again.GetAsync("/api/wallet/summary")).StatusCode);
    }

    [Fact]
    public async Task Provider_CannotEnableStaffWhoWorkForAnotherProviderNow()
    {
        using var factory = new ApiFactory();
        World world = await CreateWorldAsync(factory);
        using HttpClient admin = await LoginAsync(factory, world.AdminEmail);
        using HttpClient ownerA = await LoginAsync(factory, world.A.OwnerEmail);
        using HttpClient ownerB = await LoginAsync(factory, world.B.OwnerEmail);
        StaffAccountCreatedResponse staff = await CreateAsync(
            ownerA, ProviderCreatePath(world.A.BranchId), Request(NewEmail()));
        using HttpClient cashier = await CompletePasswordChangeAsync(factory, staff.Email, staff.TemporaryPassword);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await admin.DeleteAsync($"/api/admin/staff/{staff.StaffId}")).StatusCode);
        StaffMemberResponse moved = await ReadAsync<StaffMemberResponse>(await PostAsync(
            admin,
            "/api/admin/staff",
            new AssignStaffRequest(staff.UserId, world.B.BranchId, StaffRole.Cashier)));

        await AssertStatusAsync(HttpStatusCode.NoContent, PostAsync(ownerA, StaffPath(staff.StaffId, "disable")));
        await AssertProblemAsync(
            await PostAsync(ownerA, StaffPath(staff.StaffId, "enable")),
            HttpStatusCode.Conflict,
            "StaffAlreadyAssigned");
        foreach ((HttpClient owner, Guid id) in new[] { (ownerA, staff.StaffId), (ownerB, moved.Id) })
        {
            await AssertProblemAsync(
                await PostAsync(owner, StaffPath(id, "reset-password")),
                HttpStatusCode.Forbidden,
                "StaffAccountNotManaged");
        }

        // The new provider's cashier was not signed out or blocked by the former provider.
        Assert.Equal(HttpStatusCode.OK, (await ScanNewQrAsync(factory, world, cashier)).StatusCode);
    }

    [Theory]
    [InlineData("""{"fullName":"A","email":"a@example.com","role":"Admin"}""")]
    [InlineData("""{"fullName":"A","email":"a@example.com","role":"Provider"}""")]
    [InlineData("""{"fullName":"A","email":"a@example.com","role":7}""")]
    [InlineData("""{"fullName":"","email":"a@example.com","role":"Cashier"}""")]
    [InlineData("""{"fullName":"A","email":"not-an-email","role":"Cashier"}""")]
    [InlineData("""{"fullName":"A","email":"a@example.com","phone":"call me","role":"Cashier"}""")]
    public async Task InvalidRequest_ReturnsBadRequestAndCreatesNothing(string json)
    {
        using var factory = new ApiFactory();
        World world = await CreateWorldAsync(factory);
        using HttpClient admin = await LoginAsync(factory, world.AdminEmail);
        using HttpClient owner = await LoginAsync(factory, world.A.OwnerEmail);
        foreach ((HttpClient client, string path) in new[]
        {
            (admin, AdminCreatePath(world.A.BranchId)),
            (owner, ProviderCreatePath(world.A.BranchId))
        })
        {
            using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(path, content)).StatusCode);
        }

        Assert.Empty((await GetStaffAsync(owner)).Items);
    }

    [Fact]
    public async Task Creation_IsRateLimitedPerAdministratorAndPerProvider()
    {
        using var factory = new ApiFactory();
        factory.ConfigureTestSettings(staffAccountPermitLimit: 2);
        World world = await CreateWorldAsync(factory);
        using HttpClient admin = await LoginAsync(factory, world.AdminEmail);
        using HttpClient ownerA = await LoginAsync(factory, world.A.OwnerEmail);
        using HttpClient ownerB = await LoginAsync(factory, world.B.OwnerEmail);

        foreach ((HttpClient client, string path) in new[]
        {
            (ownerA, ProviderCreatePath(world.A.BranchId)),
            (ownerB, ProviderCreatePath(world.B.BranchId)),
            (admin, AdminCreatePath(world.A.BranchId))
        })
        {
            await CreateAsync(client, path, Request(NewEmail()));
            await CreateAsync(client, path, Request(NewEmail()));
            HttpResponseMessage limited = await PostAsync(client, path, Request(NewEmail()));
            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
            Assert.NotNull(limited.Headers.RetryAfter);
        }

        // Only creation is limited.
        Assert.Equal(4, (await GetStaffAsync(ownerA)).TotalCount);
    }

    private static async Task RunTemporaryPasswordScenarioAsync(
        WebApplicationFactory<Program> factory,
        CapturingLoggerProvider logs)
    {
        World world = await CreateWorldAsync(factory);
        using HttpClient admin = await LoginAsync(factory, world.AdminEmail);
        using HttpClient owner = await LoginAsync(factory, world.A.OwnerEmail);

        StaffAccountCreatedResponse byAdmin = await CreateAsync(
            admin, AdminCreatePath(world.A.BranchId), Request(NewEmail(), StaffRole.Manager));
        StaffAccountCreatedResponse byProvider = await CreateAsync(
            owner, ProviderCreatePath(world.A.BranchId), Request(NewEmail()));
        StaffPasswordResetResponse reset = await ReadAsync<StaffPasswordResetResponse>(
            await PostAsync(owner, StaffPath(byProvider.StaffId, "reset-password")));
        string[] passwords = [byAdmin.TemporaryPassword, byProvider.TemporaryPassword, reset.TemporaryPassword];
        Assert.Equal(3, passwords.Distinct().Count());
        Assert.All(passwords, password => Assert.False(string.IsNullOrWhiteSpace(password)));

        // The reset replaced the first password, and the new one signs in.
        await AssertStatusAsync(
            HttpStatusCode.Unauthorized,
            PostAsync(admin, "/api/auth/login", new LoginRequest(byProvider.Email, byProvider.TemporaryPassword)));
        using HttpClient cashier = await LoginAsync(factory, byProvider.Email, reset.TemporaryPassword);
        using HttpClient manager = await LoginAsync(factory, byAdmin.Email, byAdmin.TemporaryPassword);
        UserResponse profile = await ReadAsync<UserResponse>(await manager.GetAsync("/api/auth/me"));
        Assert.True(profile.MustChangePassword);
        Assert.Equal([Roles.Cashier], profile.Roles);

        IReadOnlyList<ProviderStaffResponse> listed = (await GetStaffAsync(owner)).Items;
        Assert.Equal(StaffRole.Manager, listed.Single(item => item.Id == byAdmin.StaffId).Role);
        Assert.Equal(StaffRole.Cashier, listed.Single(item => item.Id == byProvider.StaffId).Role);
        Assert.All(listed, item => Assert.True(item.CanResetPassword));

        var texts = new List<string>
        {
            await owner.GetStringAsync("/api/provider/staff"),
            await admin.GetStringAsync($"/api/admin/users?role={Roles.Cashier}&pageSize=100"),
            await admin.GetStringAsync("/api/admin/audit-logs?pageSize=100")
        };
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            List<AdminAuditLog> audit = await db.AdminAuditLogs.AsNoTracking().ToListAsync();
            Assert.Equal(world.AdminId, AuditOf(byAdmin.StaffId, "StaffAccountCreated").AdminUserId);
            Assert.Equal(world.A.OwnerId, AuditOf(byProvider.StaffId, "StaffAccountCreated").AdminUserId);
            Assert.Equal(world.A.OwnerId, AuditOf(byProvider.StaffId, "StaffPasswordReset").AdminUserId);
            texts.AddRange(audit.Select(entry => entry.DetailsJson));
            texts.AddRange((await db.Notifications.AsNoTracking().ToListAsync())
                .Select(notification => JsonSerializer.Serialize(notification)));
            Assert.All(
                await db.Users.AsNoTracking()
                    .Where(user => user.Id == byAdmin.UserId || user.Id == byProvider.UserId)
                    .ToListAsync(),
                user => Assert.True(user is { EmailConfirmed: true, MustChangePassword: true, IsActive: true }));

            AdminAuditLog AuditOf(Guid staffId, string action)
                => Assert.Single(audit, entry => entry.EntityId == staffId && entry.Action == action);
        }

        Assert.Contains(logs.Messages, message => message.Contains("staff-accounts", StringComparison.Ordinal));
        texts.AddRange(logs.Messages);
        foreach (string password in passwords)
        {
            Assert.DoesNotContain(texts, text => text.Contains(password, StringComparison.Ordinal));
        }
    }

    private static async Task RunNewCashierScenarioAsync(WebApplicationFactory<Program> factory)
    {
        World world = await CreateWorldAsync(factory);
        using HttpClient owner = await LoginAsync(factory, world.A.OwnerEmail);
        StaffAccountCreatedResponse staff = await CreateAsync(
            owner, ProviderCreatePath(world.A.BranchId), Request(NewEmail()));

        using (HttpClient gated = await LoginAsync(factory, staff.Email, staff.TemporaryPassword))
        {
            await AssertOnlyPasswordRoutesAreOpenAsync(factory, gated);
        }

        (HttpClient first, AuthResponse firstTokens) =
            await LoginWithTokensAsync(factory, staff.Email, staff.TemporaryPassword);
        using HttpClient firstSession = first;
        AuthResponse refreshed = await ReadAsync<AuthResponse>(
            await PostAsync(first, "/api/auth/refresh", new RefreshRequest(firstTokens.RefreshToken)));
        await AssertStatusAsync(
            HttpStatusCode.NoContent,
            PostAsync(first, "/api/auth/logout", new LogoutRequest(refreshed.RefreshToken)));

        using HttpClient cashier = await CompletePasswordChangeAsync(factory, staff.Email, staff.TemporaryPassword);
        CreateRedemptionTokenResponse qr = await CreateQrAsync(factory, world);
        await AssertStatusAsync(
            HttpStatusCode.OK,
            PostAsync(cashier, "/api/provider/redemptions/scan", new RedemptionTokenRequest(qr.Token)));
        await AssertStatusAsync(
            HttpStatusCode.OK,
            PostAsync(
                cashier,
                "/api/provider/redemptions/quote",
                new RedemptionQuoteRequest(qr.Token, [new RedemptionItemRequest(world.A.ItemId, 1)])));
        await AssertStatusAsync(
            HttpStatusCode.Forbidden,
            PostAsync(cashier, "/api/provider/redemptions/confirm", Confirm(qr.Token, world.B.ItemId)));
        RedemptionResponse confirmed = await ReadAsync<RedemptionResponse>(
            await PostAsync(cashier, "/api/provider/redemptions/confirm", Confirm(qr.Token, world.A.ItemId)));
        Assert.Equal(world.A.BranchId, confirmed.BranchId);
        Assert.Equal(world.A.ProviderId, confirmed.ProviderId);

        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Redemption stored = Assert.Single(await db.Redemptions.AsNoTracking().ToListAsync());
        Assert.Equal(staff.UserId, stored.CashierUserId);
        Assert.Equal(90m, (await db.UserCardBalances.AsNoTracking().SingleAsync()).RemainingAmount);
    }

    private static async Task RunDisableScenarioAsync(WebApplicationFactory<Program> factory)
    {
        World world = await CreateWorldAsync(factory);
        using HttpClient owner = await LoginAsync(factory, world.A.OwnerEmail);
        StaffAccountCreatedResponse staff = await CreateAsync(
            owner, ProviderCreatePath(world.A.BranchId), Request(NewEmail()));
        (await CompletePasswordChangeAsync(factory, staff.Email, staff.TemporaryPassword)).Dispose();
        (HttpClient cashier, AuthResponse tokens) = await LoginWithTokensAsync(factory, staff.Email, NewPassword);
        using HttpClient cashierSession = cashier;
        CreateRedemptionTokenResponse qr = await CreateQrAsync(factory, world);
        await AssertStatusAsync(
            HttpStatusCode.OK,
            PostAsync(cashier, "/api/provider/redemptions/scan", new RedemptionTokenRequest(qr.Token)));

        await AssertStatusAsync(HttpStatusCode.NoContent, PostAsync(owner, StaffPath(staff.StaffId, "disable")));
        await AssertStatusAsync(HttpStatusCode.NoContent, PostAsync(owner, StaffPath(staff.StaffId, "disable")));

        // The same, still unexpired access token stops working at once.
        await AssertStatusAsync(
            HttpStatusCode.Unauthorized,
            PostAsync(cashier, "/api/provider/redemptions/confirm", Confirm(qr.Token, world.A.ItemId)));
        await AssertStatusAsync(
            HttpStatusCode.Unauthorized,
            PostAsync(cashier, "/api/auth/refresh", new RefreshRequest(tokens.RefreshToken)));
        await AssertStatusAsync(
            HttpStatusCode.Unauthorized,
            PostAsync(cashier, "/api/auth/login", new LoginRequest(staff.Email, NewPassword)));
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Empty(await db.Redemptions.AsNoTracking().ToListAsync());
            Assert.False((await db.StaffMembers.AsNoTracking().SingleAsync(m => m.Id == staff.StaffId)).IsActive);
            Assert.False(await db.RefreshTokens.AnyAsync(t => t.UserId == staff.UserId && t.RevokedAt == null));
            Assert.Equal(1, await db.AdminAuditLogs.CountAsync(log => log.Action == "StaffDisabled"));
        }

        await AssertStatusAsync(HttpStatusCode.NoContent, PostAsync(owner, StaffPath(staff.StaffId, "enable")));
        (HttpClient enabled, AuthResponse enabledTokens) =
            await LoginWithTokensAsync(factory, staff.Email, NewPassword);
        using HttpClient enabledSession = enabled;
        Assert.Equal(HttpStatusCode.OK, (await ScanNewQrAsync(factory, world, enabled)).StatusCode);

        StaffPasswordResetResponse reset = await ReadAsync<StaffPasswordResetResponse>(
            await PostAsync(owner, StaffPath(staff.StaffId, "reset-password")));
        await AssertProblemAsync(
            await ScanNewQrAsync(factory, world, enabled),
            HttpStatusCode.Forbidden,
            "PasswordChangeRequired");
        await AssertStatusAsync(
            HttpStatusCode.Unauthorized,
            PostAsync(enabled, "/api/auth/refresh", new RefreshRequest(enabledTokens.RefreshToken)));
        using HttpClient afterReset = await LoginAsync(factory, staff.Email, reset.TemporaryPassword);
        Assert.True((await GetUserAsync(factory, staff.UserId)).MustChangePassword);
    }

    private static async Task RunIsolationScenarioAsync(WebApplicationFactory<Program> factory)
    {
        World world = await CreateWorldAsync(factory);
        using HttpClient ownerA = await LoginAsync(factory, world.A.OwnerEmail);
        using HttpClient ownerB = await LoginAsync(factory, world.B.OwnerEmail);
        using HttpClient admin = await LoginAsync(factory, world.AdminEmail);
        StaffAccountCreatedResponse staff = await CreateAsync(
            ownerB, ProviderCreatePath(world.B.BranchId), Request(NewEmail()));
        AppUser before = await GetUserAsync(factory, staff.UserId);

        string rejectedEmail = NewEmail();
        await AssertStatusAsync(
            HttpStatusCode.NotFound,
            PostAsync(ownerA, ProviderCreatePath(world.B.BranchId), Request(rejectedEmail)));
        await AssertStatusAsync(
            HttpStatusCode.NotFound,
            PostAsync(admin, AdminCreatePath(Guid.NewGuid()), Request(rejectedEmail)));
        foreach (string action in new[] { "disable", "enable", "reset-password" })
        {
            await AssertStatusAsync(HttpStatusCode.NotFound, PostAsync(ownerA, StaffPath(staff.StaffId, action)));
        }

        Assert.Empty((await GetStaffAsync(ownerA)).Items);
        Assert.Empty((await GetStaffAsync(ownerA, $"?branchId={world.B.BranchId}")).Items);
        Assert.Equal(staff.StaffId, Assert.Single((await GetStaffAsync(ownerB)).Items).Id);
        AppUser after = await GetUserAsync(factory, staff.UserId);
        Assert.True(after.IsActive);
        Assert.Equal(before.PasswordHash, after.PasswordHash);
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Users.AnyAsync(user => user.Email == rejectedEmail));
        Assert.False(await db.AdminAuditLogs.AnyAsync(log => log.AdminUserId == world.A.OwnerId));
    }

    private static async Task RunDuplicateEmailScenarioAsync(WebApplicationFactory<Program> factory)
    {
        World world = await CreateWorldAsync(factory);
        using HttpClient admin = await LoginAsync(factory, world.AdminEmail);
        using HttpClient owner = await LoginAsync(factory, world.A.OwnerEmail);
        foreach (string email in new[] { world.CustomerEmail, world.CustomerEmail.ToUpperInvariant() })
        {
            await AssertProblemAsync(
                await PostAsync(admin, AdminCreatePath(world.A.BranchId), Request(email)),
                HttpStatusCode.Conflict,
                "EmailAlreadyInUse");
            await AssertProblemAsync(
                await PostAsync(owner, ProviderCreatePath(world.A.BranchId), Request(email)),
                HttpStatusCode.Conflict,
                "EmailAlreadyInUse");
        }

        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.StaffMembers.AnyAsync());
        Assert.False(await db.AdminAuditLogs.AnyAsync());
        Assert.False((await db.Users.AsNoTracking().SingleAsync(u => u.Id == world.CustomerId)).MustChangePassword);
    }

    private static async Task AssertOnlyPasswordRoutesAreOpenAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client)
    {
        string[] open = ["/api/auth/me", "/api/auth/change-password", "/api/auth/logout", "/api/auth/refresh"];
        int blocked = 0;
        foreach (RouteEndpoint route in factory.Services.GetRequiredService<EndpointDataSource>()
            .Endpoints.OfType<RouteEndpoint>())
        {
            string template = "/" + (route.RoutePattern.RawText ?? string.Empty).TrimStart('/');
            if (!template.StartsWith("/api", StringComparison.Ordinal) ||
                route.Metadata.GetMetadata<IAllowAnonymous>() is not null ||
                open.Contains(template, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            string path = Regex.Replace(template, @"\{[^}]+\}", _ => Guid.NewGuid().ToString());
            foreach (string method in route.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), path);
                await AssertProblemAsync(
                    await client.SendAsync(request), HttpStatusCode.Forbidden, "PasswordChangeRequired");
                blocked++;
            }
        }

        Assert.True(blocked > 80, $"Only {blocked} routes were checked.");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    private static async Task<World> CreateWorldAsync(WebApplicationFactory<Program> factory)
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        UserManager<AppUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        AppUser admin = await CreateUserAsync(Roles.Admin);
        AppUser customer = await CreateUserAsync(Roles.User);
        var category = new Category { Name = $"Category {Guid.NewGuid():N}", NameAr = "فئة" };
        db.Categories.Add(category);
        ProviderWorld a = await CreateProviderAsync();
        ProviderWorld b = await CreateProviderAsync();
        db.UserCardBalances.Add(new UserCardBalance
        {
            UserCard = new UserCard
            {
                UserId = customer.Id,
                CardPlanId = Guid.CreateVersion7(),
                CardPlanGroupId = Guid.CreateVersion7(),
                PurchasedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
                ActivatedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(10),
                Status = UserCardStatus.Active,
                PricePaid = 100m,
                PlanName = "Staff test card",
                GroupName = "Staff test group",
                GroupType = CardPlanGroupType.Group
            },
            Kind = CardPlanEntitlementKind.GoodsCredit,
            InitialAmount = 100m,
            RemainingAmount = 100m,
            RowVersion = [1]
        });
        await db.SaveChangesAsync();
        return new World(admin.Id, admin.Email!, customer.Id, customer.Email!, a, b);

        async Task<AppUser> CreateUserAsync(string role)
        {
            string email = NewEmail();
            var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true, DisplayName = role };
            Assert.True((await users.CreateAsync(user, Password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
            return user;
        }

        async Task<ProviderWorld> CreateProviderAsync()
        {
            AppUser owner = await CreateUserAsync(Roles.Provider);
            var provider = new Provider
            {
                CategoryId = category.Id,
                Name = $"Provider {Guid.NewGuid():N}",
                OwnerUserId = owner.Id
            };
            var branch = new Branch { ProviderId = provider.Id, Name = "Main branch", Address = "Cairo" };
            var item = new CatalogItem
            {
                ProviderId = provider.Id,
                Type = CatalogItemType.Goods,
                Name = "Item",
                Price = 10m,
                IsActive = true
            };
            db.AddRange(provider, branch, item);
            return new ProviderWorld(provider.Id, owner.Id, owner.Email!, branch.Id, item.Id);
        }
    }

    private static async Task<HttpClient> CompletePasswordChangeAsync(
        WebApplicationFactory<Program> factory,
        string email,
        string temporaryPassword)
    {
        using HttpClient temporary = await LoginAsync(factory, email, temporaryPassword);
        AuthResponse changed = await ReadAsync<AuthResponse>(await PostAsync(
            temporary, "/api/auth/change-password", new ChangePasswordRequest(temporaryPassword, NewPassword)));
        return CreateClient(factory, changed);
    }

    private static async Task<CreateRedemptionTokenResponse> CreateQrAsync(
        WebApplicationFactory<Program> factory,
        World world)
    {
        using HttpClient customer = await LoginAsync(factory, world.CustomerEmail);
        return await ReadAsync<CreateRedemptionTokenResponse>(await PostAsync(customer, "/api/redemptions/qr"));
    }

    private static async Task<HttpResponseMessage> ScanNewQrAsync(
        WebApplicationFactory<Program> factory,
        World world,
        HttpClient cashier)
        => await PostAsync(
            cashier,
            "/api/provider/redemptions/scan",
            new RedemptionTokenRequest((await CreateQrAsync(factory, world)).Token));

    private static async Task<HttpClient> LoginAsync(
        WebApplicationFactory<Program> factory,
        string email,
        string password = Password)
        => (await LoginWithTokensAsync(factory, email, password)).Client;

    private static async Task<(HttpClient Client, AuthResponse Tokens)> LoginWithTokensAsync(
        WebApplicationFactory<Program> factory,
        string email,
        string password)
    {
        using HttpClient anonymous = factory.CreateClient();
        AuthResponse tokens = await ReadAsync<AuthResponse>(
            await PostAsync(anonymous, "/api/auth/login", new LoginRequest(email, password)));
        return (CreateClient(factory, tokens), tokens);
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory, AuthResponse tokens)
    {
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        return client;
    }

    private static async Task<AppUser> GetUserAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Users.AsNoTracking().SingleAsync(user => user.Id == userId);
    }

    private static async Task<PagedResult<ProviderStaffResponse>> GetStaffAsync(
        HttpClient owner,
        string query = "")
        => await ReadAsync<PagedResult<ProviderStaffResponse>>(await owner.GetAsync("/api/provider/staff" + query));

    private static async Task<StaffAccountCreatedResponse> CreateAsync(
        HttpClient client,
        string path,
        CreateStaffAccountRequest request)
    {
        HttpResponseMessage response = await PostAsync(client, path, request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<StaffAccountCreatedResponse>(response);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object? payload = null)
        => client.PostAsync(path, payload is null ? null : JsonContent.Create(payload, options: JsonOptions));

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<T>(body, JsonOptions)!;
    }

    private static async Task AssertStatusAsync(HttpStatusCode expected, Task<HttpResponseMessage> pending)
    {
        HttpResponseMessage response = await pending;
        Assert.True(
            expected == response.StatusCode,
            $"Expected {(int)expected}, got {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        await AssertStatusAsync(status, Task.FromResult(response));
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, problem.GetProperty("code").GetString());
    }

    private static CreateStaffAccountRequest Request(string email, StaffRole role = StaffRole.Cashier)
        => new("Staff member", email, "+20 100 000 0000", role);

    private static ConfirmRedemptionRequest Confirm(string token, Guid itemId)
        => new(token, [new RedemptionItemRequest(itemId, 1)], $"staff-{Guid.NewGuid():N}");

    private static string AdminCreatePath(Guid branchId) => $"/api/admin/branches/{branchId}/staff-accounts";

    private static string ProviderCreatePath(Guid branchId) => $"/api/provider/branches/{branchId}/staff-accounts";

    private static string StaffPath(Guid staffId, string action) => $"/api/provider/staff/{staffId}/{action}";

    private static string NewEmail() => $"staff-{Guid.NewGuid():N}@example.com";

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private sealed record World(
        Guid AdminId,
        string AdminEmail,
        Guid CustomerId,
        string CustomerEmail,
        ProviderWorld A,
        ProviderWorld B);

    private sealed record ProviderWorld(
        Guid ProviderId,
        Guid OwnerId,
        string OwnerEmail,
        Guid BranchId,
        Guid ItemId);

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
                => messages.Enqueue($"{formatter(state, exception)} {exception}");
        }
    }
}
