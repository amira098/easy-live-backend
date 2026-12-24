using System.ComponentModel.DataAnnotations;

namespace MoneyGrowth.Api.Features.Notifications;

public sealed class NotificationSettings
{
    public const string SectionName = "Notifications";

    [Range(1, 168)]
    public int ExpiryGraceHours { get; set; } = 12;

    [Range(1, 3650)]
    public int ReadRetentionDays { get; set; } = 90;

    [Range(1, 1000)]
    public int ExpiryBatchSize { get; set; } = 100;

    [Range(1, 1440)]
    public int JobIntervalMinutes { get; set; } = 60;

    [Range(1, 1000)]
    public int CardExpiryBatchSize { get; set; } = 100;

    [Range(1, 1440)]
    public int CardExpiryJobIntervalMinutes { get; set; } = 60;
}
