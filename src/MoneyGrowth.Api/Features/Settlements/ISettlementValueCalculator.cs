using System.Linq.Expressions;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.Settlements;

public interface ISettlementValueCalculator
{
    /// <summary>
    /// What the provider is owed for one line, for use inside a query. Prices are stored with two decimals and
    /// quantities are whole numbers, so in the database this needs no rounding.
    /// </summary>
    Expression<Func<RedemptionLine, decimal>> LineAmount { get; }

    decimal Calculate(RedemptionLine redemptionLine);
}

public sealed class SettlementValueCalculator : ISettlementValueCalculator
{
    private static readonly Expression<Func<RedemptionLine, decimal>> Amount =
        line => line.UnitPriceSnapshot * line.Quantity;

    private static readonly Func<RedemptionLine, decimal> CompiledAmount = Amount.Compile();

    public Expression<Func<RedemptionLine, decimal>> LineAmount => Amount;

    public decimal Calculate(RedemptionLine redemptionLine)
        => SettlementMath.RoundMoney(CompiledAmount(redemptionLine));
}

public static class SettlementMath
{
    public static decimal RoundMoney(decimal amount)
        => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
}
