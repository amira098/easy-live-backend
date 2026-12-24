using System.Text.Json;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.Settlements;

public static class AdminAuditLogFactory
{
    public static AdminAuditLog Create(
        Guid adminUserId,
        string action,
        string entityType,
        Guid entityId,
        object details)
        => new()
        {
            AdminUserId = adminUserId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            DetailsJson = JsonSerializer.Serialize(details)
        };
}
