using System.Diagnostics;
using OpenTelemetry;

namespace MoneyGrowth.Api.Common.Observability;

public sealed class PrivacyActivityProcessor : BaseProcessor<Activity>
{
    public override void OnStart(Activity activity)
        => Sanitize(activity);

    public override void OnEnd(Activity activity)
        => Sanitize(activity);

    private static void Sanitize(Activity activity)
    {
        foreach (KeyValuePair<string, object?> tag in activity.TagObjects.ToArray())
        {
            string key = tag.Key;
            if (IsSensitiveKey(key))
            {
                activity.SetTag(key, null);
            }
        }

        string? route = activity.GetTagItem("http.route") as string;
        if (route is not null)
        {
            string? method = activity.GetTagItem("http.request.method") as string
                ?? activity.GetTagItem("http.method") as string;
            activity.DisplayName = method is null ? route : $"{method} {route}";
            activity.SetTag("url.path", route);
            activity.SetTag("http.target", route);
        }
        else
        {
            activity.SetTag("url.path", null);
            activity.SetTag("http.target", null);
            activity.SetTag("http.url", null);
            activity.SetTag("url.full", null);
            string? method = activity.GetTagItem("http.request.method") as string
                ?? activity.GetTagItem("http.method") as string;
            activity.DisplayName = method is null ? "http request" : $"{method} unmatched";
        }
    }

    private static bool IsSensitiveKey(string key)
    {
        string normalized = key.Replace('.', '_').Replace('-', '_');
        return normalized.Contains("authorization", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("cookie", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("password", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("email", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("token", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("qr", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("query", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("body", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("request_header", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("response_header", StringComparison.OrdinalIgnoreCase) ||
            normalized is "url_full" or "http_url" or "http_target";
    }
}
