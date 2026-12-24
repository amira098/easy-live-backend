namespace MoneyGrowth.Api.Domain;

public enum NotificationType
{
    CardActivated,
    CardCancelled,
    RedemptionCompleted,
    RedemptionReversed,
    CardExpiring,
    CardExpired,
    SettlementPaid
}

public sealed class Notification : BaseEntity
{
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public NotificationType Type { get; set; }
    public string Title { get; set; } = string.Empty;
    public string TitleAr { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string BodyAr { get; set; } = string.Empty;
    public string DataJson { get; set; } = "{}";
    public bool IsRead { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}

public enum DevicePlatform
{
    Android,
    iOS
}

public sealed class DeviceToken : BaseEntity
{
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public string Token { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty;
    public DevicePlatform Platform { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }
    public bool IsActive { get; set; } = true;
}

public enum ExpiryNotificationStatus
{
    Sent,
    Skipped
}

public sealed class CardExpiryNotification : BaseEntity
{
    public Guid CardId { get; set; }
    public UserCard Card { get; set; } = null!;
    public int ThresholdDays { get; set; }
    public ExpiryNotificationStatus Status { get; set; }
}
