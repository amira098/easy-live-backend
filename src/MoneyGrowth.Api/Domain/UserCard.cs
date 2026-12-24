namespace MoneyGrowth.Api.Domain;

public enum UserCardStatus
{
    PendingPayment,
    Active,
    Expired,
    Cancelled
}

public sealed class UserCard : BaseEntity
{
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public Guid CardPlanId { get; set; }
    public Guid CardPlanGroupId { get; set; }
    public DateTimeOffset PurchasedAt { get; set; }
    public DateTimeOffset? ActivatedAt { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public UserCardStatus Status { get; set; } = UserCardStatus.PendingPayment;
    public decimal PricePaid { get; set; }
    public string PlanName { get; set; } = string.Empty;
    public string GroupName { get; set; } = string.Empty;
    public CardPlanGroupType GroupType { get; set; }
    public Guid? CategoryId { get; set; }
    public int? ValidityDaysSnapshot { get; set; }
    public string EntitlementsSnapshot { get; set; } = "[]";
    public ICollection<UserCardBalance> Balances { get; set; } = [];
}
