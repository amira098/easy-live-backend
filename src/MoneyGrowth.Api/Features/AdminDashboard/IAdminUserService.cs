using MoneyGrowth.Api.Common.Pagination;

namespace MoneyGrowth.Api.Features.AdminDashboard;

public interface IAdminUserService
{
    Task<PagedResult<AdminUserResponse>> GetUsersAsync(
        string? search,
        string? role,
        bool? isActive,
        int? page,
        int? pageSize,
        CancellationToken ct);

    Task<AdminUserDetailsResponse> GetUserAsync(Guid userId, CancellationToken ct);

    Task DisableAsync(
        Guid adminUserId,
        Guid userId,
        DisableUserRequest request,
        CancellationToken ct);

    Task EnableAsync(Guid adminUserId, Guid userId, CancellationToken ct);

    Task<IReadOnlyList<string>> SetRolesAsync(
        Guid adminUserId,
        Guid userId,
        SetUserRolesRequest request,
        CancellationToken ct);

    Task<ResetUserPasswordResponse> ResetPasswordAsync(
        Guid adminUserId,
        Guid userId,
        CancellationToken ct);

    Task<AdminUserLedgerResponse> GetLedgerAsync(
        Guid userId,
        int? page,
        int? pageSize,
        CancellationToken ct);
}
