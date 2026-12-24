namespace MoneyGrowth.Api.Payments;

public interface IPaymentProvider
{
    string ProviderName { get; }

    Task<PaymentResult> StartPurchaseAsync(
        Guid userCardId,
        decimal amount,
        CancellationToken cancellationToken);
}

public sealed record PaymentResult(
    bool Accepted,
    string? Reference,
    string? Message);
