using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.Cards;

public sealed record PurchaseCardRequest(Guid CardPlanId);

public sealed record CancelCardRequest(string Reason);

public sealed record AdjustBalanceRequest(decimal Amount, string Reason);

public sealed record UserCardBalanceResponse(
    Guid Id,
    CardPlanEntitlementKind Kind,
    Guid? CategoryId,
    string? ServiceCode,
    decimal InitialAmount,
    decimal RemainingAmount);

public sealed record UserCardResponse(
    Guid Id,
    Guid UserId,
    Guid CardPlanId,
    Guid CardPlanGroupId,
    DateTimeOffset PurchasedAt,
    DateTimeOffset? ActivatedAt,
    DateTimeOffset? ExpiresAt,
    UserCardStatus Status,
    decimal PricePaid,
    string PlanName,
    string GroupName,
    CardPlanGroupType GroupType,
    Guid? CategoryId,
    IReadOnlyList<UserCardBalanceResponse> Balances);

/// <summary>One card's contribution to a wallet balance.</summary>
public sealed record WalletCardBalanceBreakdown(
    Guid CardId,
    string PlanName,
    CardPlanGroupType GroupType,
    DateTimeOffset? ExpiresAt,
    decimal RemainingAmount);

/// <summary>Service-unit quantity grouped by category and service code.</summary>
public sealed record ServiceUnitsBalanceResponse(
    Guid? CategoryId,
    string? ServiceCode,
    decimal Units,
    DateTimeOffset? NextExpiry,
    IReadOnlyList<WalletCardBalanceBreakdown> CardBreakdown);

/// <summary>Separate monetary wallet totals and service-unit balances for one user.</summary>
public sealed record WalletSummaryResponse(
    decimal GoodsBalance,
    DateTimeOffset? GoodsNextExpiry,
    IReadOnlyList<WalletCardBalanceBreakdown> GoodsCardBreakdown,
    decimal ServiceBalance,
    DateTimeOffset? ServiceNextExpiry,
    IReadOnlyList<WalletCardBalanceBreakdown> ServiceCardBreakdown,
    IReadOnlyList<ServiceUnitsBalanceResponse> ServiceUnits);

public sealed record LedgerEntryResponse(
    Guid Id,
    Guid UserCardBalanceId,
    LedgerEntryType Type,
    decimal Amount,
    decimal BalanceAfter,
    string ReferenceType,
    Guid ReferenceId,
    string? IdempotencyKey,
    string? Note,
    DateTimeOffset CreatedAt);
