using MoneyGrowth.Api.Common.Pagination;

namespace MoneyGrowth.Api.Features.Staff;

public interface IStaffAccountService
{
    Task<StaffAccountCreatedResponse> CreateAsAdminAsync(
        Guid adminUserId,
        Guid branchId,
        CreateStaffAccountRequest request,
        CancellationToken ct);

    Task<StaffAccountCreatedResponse> CreateAsProviderAsync(
        Guid ownerUserId,
        Guid branchId,
        CreateStaffAccountRequest request,
        CancellationToken ct);

    Task<PagedResult<ProviderStaffResponse>> GetProviderStaffAsync(
        Guid ownerUserId,
        Guid? branchId,
        bool? isActive,
        int? page,
        int? pageSize,
        CancellationToken ct);

    Task DisableAsync(Guid ownerUserId, Guid staffId, CancellationToken ct);

    Task EnableAsync(Guid ownerUserId, Guid staffId, CancellationToken ct);

    Task<StaffPasswordResetResponse> ResetPasswordAsync(Guid ownerUserId, Guid staffId, CancellationToken ct);
}
