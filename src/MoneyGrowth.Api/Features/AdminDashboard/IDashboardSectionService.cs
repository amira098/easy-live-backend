namespace MoneyGrowth.Api.Features.AdminDashboard;

public interface IDashboardSectionService
{
    Task<IReadOnlyList<DashboardSectionResponse>> GetAsync(
        bool includeDisabled,
        CancellationToken ct);

    Task<DashboardSectionResponse> UpdateAsync(
        Guid adminUserId,
        Guid sectionId,
        DashboardSectionUpdateRequest request,
        CancellationToken ct);
}
