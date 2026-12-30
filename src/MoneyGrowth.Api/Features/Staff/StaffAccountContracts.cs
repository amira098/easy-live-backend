using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.Staff;

public sealed record CreateStaffAccountRequest(
    string FullName,
    string Email,
    string? Phone = null,
    StaffRole Role = StaffRole.Cashier);

/// <summary>The only response that ever contains the temporary password of a new staff account.</summary>
public sealed record StaffAccountCreatedResponse(
    Guid StaffId,
    Guid UserId,
    Guid BranchId,
    string FullName,
    string Email,
    string? Phone,
    StaffRole Role,
    bool MustChangePassword,
    string TemporaryPassword);

public sealed record StaffPasswordResetResponse(string TemporaryPassword);

/// <param name="CanResetPassword">
/// False for people who registered themselves or also belong to another provider: only an administrator may
/// reset their password.
/// </param>
public sealed record ProviderStaffResponse(
    Guid Id,
    Guid UserId,
    Guid BranchId,
    string BranchName,
    string? FullName,
    string? Email,
    string? Phone,
    StaffRole Role,
    bool IsActive,
    bool AccountIsActive,
    bool MustChangePassword,
    bool CanResetPassword,
    DateTimeOffset CreatedAt);
