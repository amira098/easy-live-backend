using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using MoneyGrowth.Api.Common.Security;

namespace MoneyGrowth.Api.Auth;

public interface IAccountSecurityRateLimiter
{
    bool TryAcquire(string key);
}

public sealed class AccountSecurityRateLimiter(
    TimeProvider timeProvider,
    IOptions<RateLimitingSettings> options) : IAccountSecurityRateLimiter
{
    private readonly ConcurrentDictionary<string, Window> _windows = new(StringComparer.Ordinal);

    public bool TryAcquire(string key)
    {
        RateLimitingSettings settings = options.Value;
        Window window = _windows.GetOrAdd(key, _ => new Window(
            timeProvider.GetUtcNow(),
            TimeSpan.FromSeconds(settings.AccountSecurityWindowSeconds)));
        return window.TryAcquire(
            timeProvider.GetUtcNow(),
            settings.AccountSecurityPermitLimit);
    }

    private sealed class Window(DateTimeOffset startedAt, TimeSpan duration)
    {
        private readonly object _sync = new();
        private DateTimeOffset _resetAt = startedAt.Add(duration);
        private int _count;

        public bool TryAcquire(DateTimeOffset now, int permitLimit)
        {
            lock (_sync)
            {
                if (now >= _resetAt)
                {
                    _resetAt = now.Add(duration);
                    _count = 0;
                }

                if (_count >= permitLimit)
                {
                    return false;
                }

                _count++;
                return true;
            }
        }
    }
}
