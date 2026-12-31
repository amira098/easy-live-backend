namespace MoneyGrowth.Api.Domain;

public enum RedemptionStatus
{
    Completed,
    Reversed
}

public sealed class Redemption : BaseEntity
{
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public Guid BranchId { get; set; }
    public Branch Branch { get; set; } = null!;
    public Guid ProviderId { get; set; }
    public Provider Provider { get; set; } = null!;
    public Guid CashierUserId { get; set; }

    /// <summary>The QR token this redemption used. Null only for redemptions older than this column.</summary>
    public Guid? RedemptionTokenId { get; set; }
    public RedemptionToken? RedemptionToken { get; set; }
    public decimal TotalAmount { get; set; }
    public RedemptionStatus Status { get; set; } = RedemptionStatus.Completed;
    public string IdempotencyKey { get; set; } = string.Empty;
    public DateTimeOffset? ReversedAt { get; set; }
    public string? ReversalReason { get; set; }
    public string? ReversalNotes { get; set; }
    public byte[] RowVersion { get; set; } = [1];
    public ICollection<RedemptionLine> Lines { get; set; } = [];
    public ICollection<SettlementLine> SettlementLines { get; set; } = [];

    public void AdvanceRowVersion()
        => RowVersion = Guid.CreateVersion7().ToByteArray();
}

public sealed class RedemptionLine : BaseEntity
{
    public Guid RedemptionId { get; set; }
    public Redemption Redemption { get; set; } = null!;
    public Guid CatalogItemId { get; set; }
    public CatalogItemType Type { get; set; }
    public string ItemNameSnapshot { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPriceSnapshot { get; set; }
    public decimal LineTotal { get; set; }
    public ICollection<RedemptionLineAllocation> Allocations { get; set; } = [];
}

public sealed class RedemptionLineAllocation : BaseEntity
{
    public Guid RedemptionLineId { get; set; }
    public RedemptionLine RedemptionLine { get; set; } = null!;
    public Guid UserCardBalanceId { get; set; }
    public UserCardBalance UserCardBalance { get; set; } = null!;
    public decimal AmountOrUnitsDeducted { get; set; }
}
