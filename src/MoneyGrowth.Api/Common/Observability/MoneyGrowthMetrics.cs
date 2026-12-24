using System.Diagnostics.Metrics;

namespace MoneyGrowth.Api.Common.Observability;

public sealed class MoneyGrowthMetrics : IDisposable
{
    public const string MeterName = "MoneyGrowth.Api";

    private static readonly HashSet<string> RedemptionFailureReasons =
    [
        "invalid_token",
        "token_locked",
        "insufficient_balance",
        "provider_mismatch",
        "concurrency_conflict",
        "other"
    ];

    private readonly Meter _meter = new(MeterName);
    private readonly Counter<long> _redemptionsCompleted;
    private readonly Counter<long> _redemptionsFailed;
    private readonly Counter<long> _concurrencyConflicts;
    private readonly Counter<long> _qrTokensCreated;
    private readonly Counter<long> _qrTokensLocked;
    private readonly Counter<long> _cardActivations;
    private readonly Histogram<double> _jobRunDuration;

    public MoneyGrowthMetrics()
    {
        _redemptionsCompleted = _meter.CreateCounter<long>("moneygrowth.redemptions.completed");
        _redemptionsFailed = _meter.CreateCounter<long>("moneygrowth.redemptions.failed");
        _concurrencyConflicts = _meter.CreateCounter<long>("moneygrowth.concurrency.conflicts");
        _qrTokensCreated = _meter.CreateCounter<long>("moneygrowth.qr_tokens.created");
        _qrTokensLocked = _meter.CreateCounter<long>("moneygrowth.qr_tokens.locked");
        _cardActivations = _meter.CreateCounter<long>("moneygrowth.cards.activated");
        _jobRunDuration = _meter.CreateHistogram<double>("moneygrowth.jobs.duration", "ms");
    }

    public void RecordRedemptionCompleted()
        => _redemptionsCompleted.Add(1);

    public void RecordRedemptionFailed(string reason)
        => _redemptionsFailed.Add(
            1,
            new KeyValuePair<string, object?>(
                "reason",
                RedemptionFailureReasons.Contains(reason) ? reason : "other"));

    public void RecordConcurrencyConflict()
        => _concurrencyConflicts.Add(1);

    public void RecordQrTokenCreated()
        => _qrTokensCreated.Add(1);

    public void RecordQrTokenLocked()
        => _qrTokensLocked.Add(1);

    public void RecordCardActivated()
        => _cardActivations.Add(1);

    public void RecordJobDuration(string jobName, TimeSpan duration)
        => _jobRunDuration.Record(
            duration.TotalMilliseconds,
            new KeyValuePair<string, object?>("job", jobName));

    public void Dispose()
        => _meter.Dispose();
}
