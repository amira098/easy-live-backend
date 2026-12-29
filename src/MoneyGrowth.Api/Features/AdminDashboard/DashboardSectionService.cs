using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.Settlements;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.AdminDashboard;

public sealed class DashboardSectionService(AppDbContext db) : IDashboardSectionService
{
    public async Task<IReadOnlyList<DashboardSectionResponse>> GetAsync(
        bool includeDisabled,
        CancellationToken ct)
    {
        IQueryable<DashboardSection> query = db.DashboardSections.AsNoTracking();
        if (!includeDisabled)
        {
            query = query.Where(section => section.IsEnabled);
        }

        return await query
            .OrderBy(section => section.SortOrder)
            .ThenBy(section => section.Key)
            .Select(section => new DashboardSectionResponse(
                section.Id,
                section.Key,
                section.Title,
                section.TitleAr,
                section.IsEnabled,
                section.SortOrder,
                section.Kind,
                section.Target))
            .ToListAsync(ct);
    }

    public async Task<DashboardSectionResponse> UpdateAsync(
        Guid adminUserId,
        Guid sectionId,
        DashboardSectionUpdateRequest request,
        CancellationToken ct)
    {
        return await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
        {
            DashboardSection? section = await db.DashboardSections
                .FirstOrDefaultAsync(item => item.Id == sectionId, ct);
            if (section is null)
            {
                throw new NotFoundException("The dashboard section was not found.");
            }

            section.Title = request.Title;
            section.TitleAr = request.TitleAr;
            section.IsEnabled = request.IsEnabled;
            section.SortOrder = request.SortOrder;
            db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                adminUserId,
                "DashboardSectionUpdated",
                nameof(DashboardSection),
                section.Id,
                new
                {
                    section.Id,
                    section.Key,
                    section.Title,
                    section.TitleAr,
                    section.IsEnabled,
                    section.SortOrder,
                    section.Kind,
                    section.Target
                }));

            await db.SaveChangesAsync(ct);
            return new DashboardSectionResponse(
                section.Id,
                section.Key,
                section.Title,
                section.TitleAr,
                section.IsEnabled,
                section.SortOrder,
                section.Kind,
                section.Target);
        }, ct);
    }
}
