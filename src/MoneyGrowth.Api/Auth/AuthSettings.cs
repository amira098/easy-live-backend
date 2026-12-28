using System.Globalization;

namespace MoneyGrowth.Api.Auth;

public sealed class AuthSettings
{
    public const string SectionName = "Auth";

    public bool RequireConfirmedEmail { get; set; }

    public bool PasswordResetEnabled { get; set; }

    public string ResetPasswordUrlTemplate { get; set; } =
        "https://localhost/reset-password?userId={userId}&token={token}";

    public string ConfirmEmailUrlTemplate { get; set; } =
        "https://localhost/confirm-email?userId={userId}&token={token}";

    public string[] AllowedResetPasswordHosts { get; set; } = ["localhost"];

    public string[] AllowedConfirmEmailHosts { get; set; } = ["localhost"];

    public string BuildResetPasswordUrl(Guid userId, string token)
        => BuildUrl(ResetPasswordUrlTemplate, userId, token);

    public string BuildConfirmEmailUrl(Guid userId, string token)
        => BuildUrl(ConfirmEmailUrlTemplate, userId, token);

    private static string BuildUrl(string template, Guid userId, string token)
    {
        if (!template.Contains("{userId}", StringComparison.Ordinal) ||
            !template.Contains("{token}", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Auth URL templates must contain {userId} and {token} placeholders.");
        }

        return template
            .Replace("{userId}", Uri.EscapeDataString(userId.ToString()), StringComparison.Ordinal)
            .Replace("{token}", Uri.EscapeDataString(token), StringComparison.Ordinal);
    }
}
