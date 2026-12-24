namespace MoneyGrowth.Api.Domain;

public enum RedemptionTokenStatus
{
    Active,
    Used,
    Expired,
    Cancelled
}

public sealed class RedemptionToken : BaseEntity
{
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public string TokenHash { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
    public RedemptionTokenStatus Status { get; set; } = RedemptionTokenStatus.Active;
    public DateTimeOffset? UsedAt { get; set; }
    public int FailedAttempts { get; set; }
    public byte[] RowVersion { get; set; } = [1];

    public void AdvanceRowVersion()
        => RowVersion = Guid.CreateVersion7().ToByteArray();
}
