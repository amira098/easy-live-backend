using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.Settlements;

/// <summary>Inclusive Cairo calendar dates and provider for generating a settlement.</summary>
public sealed record GenerateSettlementRequest(
    Guid ProviderId,
    DateOnly PeriodStart,
    DateOnly PeriodEnd);

/// <summary>Payment reference supplied when an approved settlement is marked paid.</summary>
public sealed record PaySettlementRequest(string PaymentReference);

/// <summary>Snapshot of one redemption or reversal adjustment included in a settlement.</summary>
public sealed record SettlementLineResponse(
    Guid Id,
    SettlementLineKind Kind,
    Guid RedemptionId,
    decimal Amount,
    decimal CommissionPercentSnapshot,
    decimal CommissionAmount,
    decimal NetAmount,
    string? ReversalReason);

/// <summary>Settlement details including normal redemption lines and reversal adjustments separately.</summary>
public sealed record SettlementResponse(
    Guid Id,
    Guid ProviderId,
    string ProviderName,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    DateTimeOffset PeriodStartUtc,
    DateTimeOffset PeriodEndUtc,
    decimal GrossAmount,
    decimal CommissionAmount,
    decimal NetAmount,
    bool HasNegativeNet,
    SettlementStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ApprovedAt,
    Guid? ApprovedBy,
    DateTimeOffset? PaidAt,
    Guid? PaidBy,
    string? PaymentReference,
    string? Notes,
    IReadOnlyList<SettlementLineResponse> RedemptionLines,
    IReadOnlyList<SettlementLineResponse> ReversalAdjustments);

/// <summary>One snapshot line in a provider's transaction history.</summary>
public sealed record ProviderTransactionLineResponse(
    Guid CatalogItemId,
    string ItemName,
    CatalogItemType Type,
    int Quantity,
    decimal UnitPriceSnapshot,
    decimal LineTotal);

/// <summary>Provider-scoped redemption history item; customer data is limited to display name.</summary>
public sealed record ProviderTransactionResponse(
    Guid Id,
    DateTimeOffset CreatedAt,
    Guid BranchId,
    string BranchName,
    Guid CashierUserId,
    string CustomerDisplayName,
    decimal TotalAmount,
    decimal CommissionPercentSnapshot,
    RedemptionStatus Status,
    IReadOnlyList<ProviderTransactionLineResponse> Lines);

/// <summary>Summary count and gross amount for a Cairo calendar window.</summary>
public sealed record RedemptionWindowSummary(int Count, decimal GrossAmount);

/// <summary>Branch totals for the rolling dashboard's last 30 Cairo calendar days.</summary>
public sealed record ProviderBranchSummary(
    Guid BranchId,
    string BranchName,
    int Count,
    decimal GrossAmount);

/// <summary>Top catalog item aggregated from completed redemption snapshots.</summary>
public sealed record ProviderTopItem(
    Guid CatalogItemId,
    string ItemName,
    int Quantity,
    decimal Amount);

/// <summary>Provider dashboard totals and last-30-day rankings.</summary>
public sealed record ProviderDashboardResponse(
    RedemptionWindowSummary Today,
    RedemptionWindowSummary Last7Days,
    RedemptionWindowSummary Last30Days,
    IReadOnlyList<ProviderBranchSummary> BranchesLast30Days,
    IReadOnlyList<ProviderTopItem> TopItemsByQuantity,
    IReadOnlyList<ProviderTopItem> TopItemsByAmount);

/// <summary>Reason required to reverse a completed redemption.</summary>
public sealed record ReverseRedemptionRequest(string Reason);

/// <summary>One balance allocation's reversal outcome.</summary>
public sealed record ReversalAllocationResponse(
    Guid BalanceId,
    CardPlanEntitlementKind Kind,
    decimal AmountOrUnits,
    UserCardStatus CardStatus,
    bool Restored);

/// <summary>Outcome of reversing a redemption, including balances skipped for cancelled cards.</summary>
public sealed record ReverseRedemptionResponse(
    Guid RedemptionId,
    RedemptionStatus Status,
    DateTimeOffset ReversedAt,
    string ReversalReason,
    string ReversalNotes,
    IReadOnlyList<ReversalAllocationResponse> Allocations,
    bool CreatesSettlementAdjustment);
