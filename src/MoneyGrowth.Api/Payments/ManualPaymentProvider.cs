namespace MoneyGrowth.Api.Payments;

public sealed class ManualPaymentProvider : IPaymentProvider
{
    public string ProviderName => "Manual";

    public Task<PaymentResult> StartPurchaseAsync(
        Guid userCardId,
        decimal amount,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new PaymentResult(
            true,
            $"manual-{userCardId:N}",
            "Manual payment requires admin activation."));
    }
}
