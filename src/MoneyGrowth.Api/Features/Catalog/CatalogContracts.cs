using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.Catalog;

public sealed record CategoryUpsertRequest(
    string Name,
    string NameAr,
    string? IconUrl,
    int SortOrder,
    bool IsActive);

public sealed record CategoryResponse(
    Guid Id,
    string Name,
    string NameAr,
    string? IconUrl,
    int SortOrder,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);

public sealed record CreateProviderRequest(
    Guid CategoryId,
    string Name,
    string? LogoUrl,
    string OwnerEmail,
    bool IsActive = true);

public sealed record UpdateProviderRequest(
    Guid CategoryId,
    string Name,
    string? LogoUrl,
    bool IsActive);

public sealed record ProviderResponse(
    Guid Id,
    Guid CategoryId,
    string Name,
    string? LogoUrl,
    Guid OwnerUserId,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    string? OwnerTemporaryPassword = null);

public sealed record CreateBranchRequest(
    string Name,
    string Address,
    decimal Latitude,
    decimal Longitude,
    bool IsActive = true);

public sealed record UpdateBranchRequest(
    string Name,
    string Address,
    decimal Latitude,
    decimal Longitude,
    bool IsActive);

public sealed record BranchResponse(
    Guid Id,
    Guid ProviderId,
    string Name,
    string Address,
    decimal Latitude,
    decimal Longitude,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);

public sealed record AssignStaffRequest(
    Guid UserId,
    Guid BranchId,
    StaffRole Role);

public sealed record StaffMemberResponse(
    Guid Id,
    Guid UserId,
    Guid BranchId,
    StaffRole Role,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);

public sealed record CatalogProviderResponse(
    Guid Id,
    string Name,
    string? LogoUrl,
    IReadOnlyList<BranchResponse> Branches);
