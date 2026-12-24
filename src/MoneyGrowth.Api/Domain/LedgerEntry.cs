namespace MoneyGrowth.Api.Domain;

public enum LedgerEntryType
{
    Purchase,
    Redemption,
    Refund,
    Adjustment
}

public sealed class LedgerEntry
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UserCardBalanceId { get; set; }
    public UserCardBalance UserCardBalance { get; set; } = null!;
    public LedgerEntryType Type { get; set; }
    public decimal Amount { get; set; }
    public decimal BalanceAfter { get; set; }
    public string ReferenceType { get; set; } = string.Empty;
    public Guid ReferenceId { get; set; }
    public string? IdempotencyKey { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
