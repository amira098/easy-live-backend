namespace MoneyGrowth.Api.Domain;

public enum SettlementStatus
{
    Draft,
    Approved,
    Paid
}

public enum SettlementLineKind
{
    Redemption,
    ReversalAdjustment
}

public sealed class Settlement : BaseEntity
{
    public Guid ProviderId { get; set; }
    public Provider Provider { get; set; } = null!;
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public DateTimeOffset PeriodStartUtc { get; set; }
    public DateTimeOffset PeriodEndUtc { get; set; }
    public decimal GrossAmount { get; set; }
    public decimal CommissionAmount { get; set; }
    public decimal NetAmount { get; set; }
    public SettlementStatus Status { get; set; } = SettlementStatus.Draft;
    public DateTimeOffset? ApprovedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? PaidAt { get; set; }
    public Guid? PaidBy { get; set; }
    public string? PaymentReference { get; set; }
    public string? Notes { get; set; }
    public bool IsDeleted { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public byte[] RowVersion { get; set; } = [1];
    public ICollection<SettlementLine> Lines { get; set; } = [];

    public bool HasNegativeNet => NetAmount < 0m;

    public void AdvanceRowVersion()
        => RowVersion = Guid.CreateVersion7().ToByteArray();
}

public sealed class SettlementLine : BaseEntity
{
    public Guid SettlementId { get; set; }
    public Settlement Settlement { get; set; } = null!;
    public SettlementLineKind Kind { get; set; }
    public Guid RedemptionId { get; set; }
    public Redemption Redemption { get; set; } = null!;
    public decimal Amount { get; set; }
    public decimal CommissionPercentSnapshot { get; set; }
    public decimal CommissionAmount { get; set; }
    public decimal NetAmount { get; set; }
    public string? ReversalReason { get; set; }
}

public sealed class AdminAuditLog : BaseEntity
{
    public Guid AdminUserId { get; set; }
    public AppUser AdminUser { get; set; } = null!;
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public Guid EntityId { get; set; }
    public string DetailsJson { get; set; } = string.Empty;
}
