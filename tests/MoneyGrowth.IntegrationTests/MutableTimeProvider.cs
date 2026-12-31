namespace MoneyGrowth.IntegrationTests;

/// <summary>A clock that moves only when a test moves it. Elapsed-time timestamps still use the system clock.</summary>
internal sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    private DateTimeOffset _utcNow = utcNow;

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void SetUtcNow(DateTimeOffset utcNow) => _utcNow = utcNow;

    public void Advance(TimeSpan amount) => _utcNow += amount;
}
