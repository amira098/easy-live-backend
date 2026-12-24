namespace MoneyGrowth.Api.Common.Middleware;

public static class RequestLogPrivacy
{
    public static string GetSafeRequestPath(HttpContext context)
    {
        if (context.GetEndpoint() is RouteEndpoint routeEndpoint &&
            routeEndpoint.RoutePattern.RawText is { } routeTemplate)
        {
            return routeTemplate;
        }

        if (context.Request.Path.StartsWithSegments("/api/devices", StringComparison.OrdinalIgnoreCase))
        {
            return "/api/devices/{token}";
        }

        return context.Request.Path.Value ?? "/";
    }
}
