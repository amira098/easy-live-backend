using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.Redemptions;

/// <summary>Payload used to scan a customer's QR token.</summary>
public sealed record RedemptionTokenRequest(string Token);

/// <summary>An item and quantity to check or redeem at a provider.</summary>
public sealed record RedemptionItemRequest(Guid CatalogItemId, int Quantity);

/// <summary>Payload for quoting a redemption without committing deductions.</summary>
public sealed record RedemptionQuoteRequest(
    string Token,
    IReadOnlyList<RedemptionItemRequest> Items);

/// <summary>Payload for confirming a redemption exactly once per branch and key.</summary>
public sealed record ConfirmRedemptionRequest(
    string Token,
    IReadOnlyList<RedemptionItemRequest> Items,
    string IdempotencyKey);

/// <summary>One-time QR token response. The token value is returned only at creation.</summary>
public sealed record CreateRedemptionTokenResponse(Guid TokenId, string Token, DateTimeOffset ExpiresAt);

/// <summary>Current state of a previously issued QR token.</summary>
public sealed record RedemptionTokenStatusResponse(RedemptionTokenStatus Status);

/// <summary>A customer balance currently usable at the cashier's provider.</summary>
public sealed record ScannableBalanceResponse(
    Guid BalanceId,
    Guid CardId,
    CardPlanEntitlementKind Kind,
    Guid? CategoryId,
    string? ServiceCode,
    decimal RemainingAmount,
    DateTimeOffset? CardExpiresAt);

/// <summary>Customer and currently usable card balances shown after scanning a QR token.</summary>
public sealed record RedemptionScanResponse(
    Guid TokenId,
    string CustomerDisplayName,
    IReadOnlyList<ScannableBalanceResponse> Balances);

/// <summary>One balance allocation in a quote or completed redemption.</summary>
public sealed record RedemptionAllocationResponse(
    Guid BalanceId,
    CardPlanEntitlementKind Kind,
    decimal AmountOrUnitsDeducted);

/// <summary>One catalog line and its planned balance allocations.</summary>
public sealed record RedemptionLineResponse(
    Guid CatalogItemId,
    string ItemName,
    CatalogItemType Type,
    int Quantity,
    decimal UnitPrice,
    decimal LineTotal,
    IReadOnlyList<RedemptionAllocationResponse> Allocations);

/// <summary>Dry-run result for a redemption request.</summary>
public sealed record RedemptionQuoteResponse(
    decimal TotalAmount,
    IReadOnlyList<RedemptionLineResponse> Lines);

/// <summary>Persisted redemption result returned on confirmation and idempotent replay.</summary>
public sealed record RedemptionResponse(
    Guid Id,
    Guid UserId,
    Guid BranchId,
    Guid ProviderId,
    decimal TotalAmount,
    decimal CommissionPercentSnapshot,
    RedemptionStatus Status,
    string IdempotencyKey,
    DateTimeOffset CreatedAt,
    IReadOnlyList<RedemptionLineResponse> Lines);
