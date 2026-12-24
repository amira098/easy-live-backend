using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.Settlements;

public interface ISettlementValueCalculator
{
    decimal Calculate(RedemptionLine redemptionLine);
}

public sealed class SettlementValueCalculator : ISettlementValueCalculator
{
    public decimal Calculate(RedemptionLine redemptionLine)
        => SettlementMath.RoundMoney(redemptionLine.UnitPriceSnapshot * redemptionLine.Quantity);
}

public static class SettlementMath
{
    public static decimal RoundMoney(decimal amount)
        => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);

    public static SettlementLineAmounts CalculateLine(decimal amount, decimal commissionPercent)
    {
        decimal roundedAmount = RoundMoney(amount);
        decimal commission = RoundMoney(roundedAmount * commissionPercent / 100m);
        return new SettlementLineAmounts(
            roundedAmount,
            commission,
            RoundMoney(roundedAmount - commission));
    }
}

public readonly record struct SettlementLineAmounts(
    decimal Amount,
    decimal CommissionAmount,
    decimal NetAmount);
