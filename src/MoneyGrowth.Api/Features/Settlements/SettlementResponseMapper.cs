using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.Settlements;

public static class SettlementResponseMapper
{
    public static SettlementResponse Map(Settlement settlement, string? providerName = null)
    {
        List<SettlementLineResponse> redemptionLines = settlement.Lines
            .Where(line => line.Kind == SettlementLineKind.Redemption)
            .OrderBy(line => line.CreatedAt)
            .Select(ToLineResponse)
            .ToList();
        List<SettlementLineResponse> adjustments = settlement.Lines
            .Where(line => line.Kind == SettlementLineKind.ReversalAdjustment)
            .OrderBy(line => line.CreatedAt)
            .Select(ToLineResponse)
            .ToList();

        return new SettlementResponse(
            settlement.Id,
            settlement.ProviderId,
            providerName ?? settlement.Provider.Name,
            settlement.PeriodStart,
            settlement.PeriodEnd,
            settlement.PeriodStartUtc,
            settlement.PeriodEndUtc,
            settlement.GrossAmount,
            settlement.CommissionAmount,
            settlement.NetAmount,
            settlement.HasNegativeNet,
            settlement.Status,
            settlement.CreatedAt,
            settlement.ApprovedAt,
            settlement.ApprovedBy,
            settlement.PaidAt,
            settlement.PaidBy,
            settlement.PaymentReference,
            settlement.Notes,
            redemptionLines,
            adjustments);
    }

    private static SettlementLineResponse ToLineResponse(SettlementLine line)
        => new(
            line.Id,
            line.Kind,
            line.RedemptionId,
            line.Amount,
            line.CommissionPercentSnapshot,
            line.CommissionAmount,
            line.NetAmount,
            line.ReversalReason ?? line.Redemption?.ReversalReason);
}
