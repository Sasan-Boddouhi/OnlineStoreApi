using Application.Options;
using BusinessLogic.Services.Interfaces;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Batch 47 (SEC-03): پیاده‌سازی درون‌حافظه‌ای <see cref="ILoginThrottle"/> (singleton). زمان‌ها از <see cref="TimeProvider"/>
/// خوانده می‌شوند؛ انقضای مدخل‌های کش فقط برای آزاد کردن حافظه است و درستی به آن وابسته نیست.
/// </summary>
public sealed class LoginThrottle : ILoginThrottle, IDisposable
{
    private sealed class State
    {
        public int Failures;
        public DateTime LastFailureUtc;
        public DateTime BlockedUntilUtc;
    }

    private readonly LoginThrottleOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly object _gate = new();
    private MemoryCache _cache;

    public LoginThrottle(IOptions<LoginThrottleOptions> options, TimeProvider timeProvider)
    {
        _options = options.Value;
        _timeProvider = timeProvider;
        _cache = NewCache();
    }

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    private TimeSpan Window => TimeSpan.FromMinutes(_options.FailureWindowMinutes);

    public TimeSpan? GetRetryAfter(string phoneKey, string? clientIp)
    {
        var now = UtcNow;
        lock (_gate)
        {
            var until = Max(BlockedUntil(PairKey(phoneKey, clientIp), now), BlockedUntil(PhoneKey(phoneKey), now));
            return until > now ? until - now : null;
        }
    }

    public void RecordFailure(string phoneKey, string? clientIp)
    {
        var now = UtcNow;
        lock (_gate)
        {
            Fail(PairKey(phoneKey, clientIp), _options.FreeFailuresPerPhoneAndIp, now);
            Fail(PhoneKey(phoneKey), _options.FreeFailuresPerPhone, now);
        }
    }

    public void RecordSuccess(string phoneKey, string? clientIp)
    {
        lock (_gate)
        {
            _cache.Remove(PairKey(phoneKey, clientIp));
            _cache.Remove(PhoneKey(phoneKey));
        }
    }

    /// <summary>همهٔ شمارش‌ها را پاک می‌کند (تست‌ها بین سناریوها).</summary>
    public void Reset()
    {
        lock (_gate)
        {
            var old = _cache;
            _cache = NewCache();
            old.Dispose();
        }
    }

    public void Dispose() => _cache.Dispose();

    private void Fail(string key, int freeFailures, DateTime now)
    {
        var state = _cache.Get<State>(key);
        if (state is null || now - state.LastFailureUtc > Window)
            state = new State();

        state.Failures++;
        state.LastFailureUtc = now;

        if (state.Failures >= freeFailures)
        {
            // ۳۰ ثانیه، ۶۰، ۱۲۰، … تا سقف؛ توان محدود تا سرریز نشود.
            var exponent = Math.Min(state.Failures - freeFailures, 20);
            var seconds = Math.Min((double)_options.BaseDelaySeconds * Math.Pow(2, exponent), _options.MaxDelaySeconds);
            state.BlockedUntilUtc = now.AddSeconds(seconds);
        }

        _cache.Set(key, state, new MemoryCacheEntryOptions
        {
            Size = 1,
            SlidingExpiration = Window + TimeSpan.FromSeconds(_options.MaxDelaySeconds)
        });
    }

    private DateTime BlockedUntil(string key, DateTime now)
    {
        var state = _cache.Get<State>(key);
        return state is null || now - state.LastFailureUtc > Window ? DateTime.MinValue : state.BlockedUntilUtc;
    }

    private MemoryCache NewCache() => new(new MemoryCacheOptions { SizeLimit = _options.MaxTrackedKeys });

    private static string PairKey(string phoneKey, string? clientIp) => $"pi|{phoneKey}|{clientIp ?? "unknown"}";

    private static string PhoneKey(string phoneKey) => $"p|{phoneKey}";

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
}
