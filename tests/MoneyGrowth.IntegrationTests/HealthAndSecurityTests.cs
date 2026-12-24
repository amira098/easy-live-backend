using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MoneyGrowth.Api.Auth;

namespace MoneyGrowth.IntegrationTests;

[Collection(ApiCollection.Name)]
public class HealthAndSecurityTests(ApiFactory factory)
{
    [Fact]
    public async Task Health_IsAnonymous()
    {
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task LivenessAndReadiness_AreAnonymousAndDoNotExposeDependencyDetails()
    {
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage live = await client.GetAsync("/health/live");
        HttpResponseMessage ready = await client.GetAsync("/health/ready");
        string liveBody = await live.Content.ReadAsStringAsync();
        string readyBody = await ready.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal("Healthy", liveBody);
        Assert.Equal("Healthy", readyBody);
        Assert.DoesNotContain("database", readyBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("connection", readyBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ProblemDetails_ContainsTheReturnedCorrelationId()
    {
        using HttpClient client = factory.CreateClient();
        HttpResponseMessage registration = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest($"correlation-{Guid.NewGuid():N}@example.com", "UserPass1", null));
        AuthResponse auth = (await registration.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/notifications/{Guid.NewGuid()}/read");
        request.Headers.Add("X-Correlation-Id", "error-correlation-42");

        HttpResponseMessage response = await client.SendAsync(request);
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("error-correlation-42", response.Headers.GetValues("X-Correlation-Id").Single());
        Assert.Equal(
            "error-correlation-42",
            body.RootElement.GetProperty("correlationId").GetString());
    }

    [Fact]
    public async Task ProtectedEndpoint_WithoutToken_Returns401()
    {
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Responses_CarryCorrelationIdAndSecurityHeaders()
    {
        using HttpClient client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("X-Correlation-Id", "test-correlation-123");

        HttpResponseMessage response = await client.SendAsync(request);

        Assert.Equal("test-correlation-123", response.Headers.GetValues("X-Correlation-Id").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
    }

    [Fact]
    public async Task InvalidCorrelationId_IsReplaced()
    {
        using HttpClient client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("X-Correlation-Id", "bad id with spaces!");

        HttpResponseMessage response = await client.SendAsync(request);

        string returned = response.Headers.GetValues("X-Correlation-Id").Single();
        Assert.NotEqual("bad id with spaces!", returned);
        Assert.Matches("^[A-Za-z0-9\\-_]{1,64}$", returned);
    }
}
