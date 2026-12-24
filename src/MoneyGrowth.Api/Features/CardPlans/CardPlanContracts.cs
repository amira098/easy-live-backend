using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.CardPlans;

/// <summary>Creates or updates a card-plan group.</summary>
public sealed record CardPlanGroupUpsertRequest(
    CardPlanGroupType Type,
    Guid? CategoryId,
    string Name,
    string NameAr,
    string? Description,
    string? ImageUrl,
    bool IsActive,
    int SortOrder);

public sealed record CardPlanGroupResponse(
    Guid Id,
    CardPlanGroupType Type,
    Guid? CategoryId,
    string Name,
    string NameAr,
    string? Description,
    string? ImageUrl,
    bool IsActive,
    int SortOrder,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);

public sealed record CardPlanEntitlementRequest(
    CardPlanEntitlementKind Kind,
    decimal Amount,
    Guid? CategoryId,
    string? ServiceCode);

public sealed record CardPlanEntitlementResponse(
    Guid Id,
    CardPlanEntitlementKind Kind,
    decimal Amount,
    Guid? CategoryId,
    string? ServiceCode,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);

public sealed record CreateCardPlanRequest(
    Guid CardPlanGroupId,
    string Name,
    decimal Price,
    int? ValidityDays,
    bool IsActive,
    int SortOrder,
    IReadOnlyList<CardPlanEntitlementRequest> Entitlements);

public sealed record UpdateCardPlanRequest(
    string Name,
    decimal Price,
    int? ValidityDays,
    bool IsActive,
    int SortOrder);

public sealed record CardPlanResponse(
    Guid Id,
    Guid CardPlanGroupId,
    string Name,
    decimal Price,
    int? ValidityDays,
    bool IsActive,
    int SortOrder,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    IReadOnlyList<CardPlanEntitlementResponse> Entitlements);
