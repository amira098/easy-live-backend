namespace MoneyGrowth.Api.Domain;

public sealed class UserCardBalance : BaseEntity
{
    public Guid UserCardId { get; set; }
    public UserCard UserCard { get; set; } = null!;
    public CardPlanEntitlementKind Kind { get; set; }
    public Guid? CategoryId { get; set; }
    public string? ServiceCode { get; set; }
    public decimal InitialAmount { get; set; }
    public decimal RemainingAmount { get; set; }
    public byte[] RowVersion { get; set; } = [1];
    public ICollection<LedgerEntry> LedgerEntries { get; set; } = [];

    public void AdvanceRowVersion()
        => RowVersion = Guid.CreateVersion7().ToByteArray();
}
