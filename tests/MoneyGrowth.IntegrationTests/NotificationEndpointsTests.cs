using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Pagination;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.Notifications;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class NotificationEndpointsTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    [Fact]
    public async Task Notifications_AreOwnOnlyAndCanBeReadIdempotently()
    {
        (HttpClient owner, Guid ownerId) = await CreateUserClientAsync();
        using (owner)
        {
            (HttpClient other, _) = await CreateUserClientAsync();
            using (other)
            using (IServiceScope scope = factory.Services.CreateScope())
            {
                AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                Notification own = CreateNotification(ownerId, "Private notice");
                Notification foreign = CreateNotification(GetUserId(other), "Other user's notice");
                db.Notifications.AddRange(own, foreign);
                await db.SaveChangesAsync();

                HttpResponseMessage listResponse = await owner.GetAsync(
                    "/api/notifications?unreadOnly=true&page=1&pageSize=10");
                string listBody = await listResponse.Content.ReadAsStringAsync();
                var page = JsonSerializer.Deserialize<PagedResult<NotificationResponse>>(listBody, JsonOptions);
                Assert.True(listResponse.StatusCode == HttpStatusCode.OK, listBody);
                Assert.NotNull(page);
                Assert.Single(page.Items);
                Assert.Equal(own.Id, page.Items[0].Id);

                Assert.Equal(HttpStatusCode.NotFound, (await owner.PostAsync(
                    $"/api/notifications/{foreign.Id}/read",
                    null)).StatusCode);
                Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsync(
                    $"/api/notifications/{own.Id}/read",
                    null)).StatusCode);
                Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsync(
                    $"/api/notifications/{own.Id}/read",
                    null)).StatusCode);

                int unreadCount = (await (await owner.GetAsync("/api/notifications/unread-count"))
                    .Content.ReadFromJsonAsync<UnreadNotificationCountResponse>(JsonOptions))!.Count;
                Assert.Equal(0, unreadCount);

                string listJson = await (await other.GetAsync("/api/notifications"))
                    .Content.ReadAsStringAsync();
                Assert.DoesNotContain(own.Id.ToString(), listJson, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public async Task DeviceTokenTransfersToNewOwnerAndDeleteIsOwnerScoped()
    {
        (HttpClient previousOwner, Guid previousOwnerId) = await CreateUserClientAsync();
        (HttpClient newOwner, Guid newOwnerId) = await CreateUserClientAsync();
        using (previousOwner)
        using (newOwner)
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            const string token = "private-device-token-value";
            HttpResponseMessage registration = await previousOwner.PostAsJsonAsync(
                "/api/devices",
                new RegisterDeviceRequest(token, DevicePlatform.Android));
            Assert.Equal(HttpStatusCode.NoContent, registration.StatusCode);

            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Notification previousNotification = CreateNotification(previousOwnerId, "Previous owner");
            Notification currentNotification = CreateNotification(newOwnerId, "Current owner");
            db.Notifications.AddRange(previousNotification, currentNotification);
            await db.SaveChangesAsync();

            var logMessages = new List<string>();
            var tokenService = new DeviceTokenService(
                db,
                TimeProvider.System,
                new CapturingLogger<DeviceTokenService>(logMessages));
            await tokenService.RegisterAsync(
                newOwnerId,
                new RegisterDeviceRequest(token, DevicePlatform.iOS),
                CancellationToken.None);

            List<DeviceToken> bindings = await db.DeviceTokens
                .AsNoTracking()
                .Where(device => device.TokenHash != string.Empty)
                .ToListAsync();
            DeviceToken binding = Assert.Single(bindings);
            Assert.Equal(newOwnerId, binding.UserId);
            Assert.Equal(DevicePlatform.iOS, binding.Platform);
            Assert.True(binding.IsActive);
            Assert.DoesNotContain(logMessages, message => message.Contains(token, StringComparison.Ordinal));

            var sender = new CapturingPushSender();
            var delivery = new NotificationDeliveryService(
                db,
                sender,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<NotificationDeliveryService>.Instance);
            await delivery.DeliverAsync(previousNotification.Id, CancellationToken.None);
            Assert.Empty(sender.Deliveries);

            await delivery.DeliverAsync(currentNotification.Id, CancellationToken.None);
            Assert.Equal(token, Assert.Single(sender.Deliveries).Token);

            Assert.Equal(HttpStatusCode.NoContent, (await previousOwner.DeleteAsync(
                $"/api/devices/{Uri.EscapeDataString(token)}")).StatusCode);
            Assert.True(await db.DeviceTokens.AsNoTracking().AnyAsync(
                device => device.UserId == newOwnerId && device.IsActive));

            Assert.Equal(HttpStatusCode.NoContent, (await newOwner.DeleteAsync(
                $"/api/devices/{Uri.EscapeDataString(token)}")).StatusCode);
            Assert.False(await db.DeviceTokens.AsNoTracking().AnyAsync(
                device => device.UserId == newOwnerId && device.IsActive));

            const string invalidToken = "provider-reported-invalid-token";
            await tokenService.RegisterAsync(
                newOwnerId,
                new RegisterDeviceRequest(invalidToken, DevicePlatform.Android),
                CancellationToken.None);
            Notification invalidTokenNotification = CreateNotification(newOwnerId, "Invalid token test");
            db.Notifications.Add(invalidTokenNotification);
            await db.SaveChangesAsync();
            sender.Result = PushSendResult.InvalidToken;
            await delivery.DeliverAsync(invalidTokenNotification.Id, CancellationToken.None);
            Assert.False(await db.DeviceTokens.AsNoTracking().AnyAsync(
                device => device.TokenHash != string.Empty &&
                    device.UserId == newOwnerId &&
                    device.IsActive));
            Assert.DoesNotContain(logMessages, message =>
                message.Contains(token, StringComparison.Ordinal) ||
                message.Contains(invalidToken, StringComparison.Ordinal));
        }
    }

    private async Task<(HttpClient Client, Guid UserId)> CreateUserClientAsync()
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AppUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        ITokenService tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
        string email = $"notification-{Guid.NewGuid():N}@example.com";
        var user = new AppUser { Email = email, UserName = email, EmailConfirmed = true };
        Assert.True((await users.CreateAsync(user, "UserPass1")).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, Roles.User)).Succeeded);

        AccessToken token = tokenService.CreateAccessToken(user, [Roles.User]);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return (client, user.Id);
    }

    private static Guid GetUserId(HttpClient client)
    {
        string? value = client.DefaultRequestHeaders.Authorization?.Parameter;
        if (value is null)
        {
            throw new InvalidOperationException("The test client has no bearer token.");
        }

        System.IdentityModel.Tokens.Jwt.JwtSecurityToken jwt =
            new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().ReadJwtToken(value);
        return Guid.Parse(jwt.Subject);
    }

    private static Notification CreateNotification(Guid userId, string title)
        => new()
        {
            UserId = userId,
            Type = NotificationType.CardActivated,
            Title = title,
            TitleAr = "إشعار",
            Body = "A notification",
            BodyAr = "إشعار",
            DataJson = "{}",
            CreatedAt = DateTimeOffset.UtcNow
        };

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private sealed class CapturingPushSender : IPushSender
    {
        public List<(string Token, PushNotificationPayload Payload)> Deliveries { get; } = [];
        public PushSendResult Result { get; set; } = PushSendResult.Sent;

        public Task<PushSendResult> SendAsync(
            string deviceToken,
            PushNotificationPayload payload,
            CancellationToken ct)
        {
            Deliveries.Add((deviceToken, payload));
            return Task.FromResult(Result);
        }
    }

    private sealed class CapturingLogger<T>(List<string> messages) : Microsoft.Extensions.Logging.ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
            => messages.Add(formatter(state, exception));
    }
}
