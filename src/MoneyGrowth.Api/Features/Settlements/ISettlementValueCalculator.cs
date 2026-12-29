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
}
