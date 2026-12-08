using Application.Options;
using Microsoft.Extensions.Caching.Memory;

namespace Online_Store_Application.Middleware;

/// <summary>
/// Batch 47 (SEC-03): سقف کل درخواست‌های ورود برای هر IP، جدا از سهمیهٔ هر (IP، شماره).
/// ASP.NET Core روی یک endpoint فقط یک سیاست محدودیت نرخ اجرا می‌کند، پس این سقف پیش از
/// <c>UseRateLimiter</c> در <see cref="LoginPhonePartitionMiddleware"/> شمرده می‌شود و همان پاسخ 429 را می‌دهد.
/// پنجرهٔ ثابت و درون‌حافظه است (استقرار تک‌گره، N19)؛ زمان از <see cref="TimeProvider"/> می‌آید تا تست بدون انتظار واقعی باشد.
/// </summary>
public sealed class LoginRequestCounter : IDisposable
{
    private sealed class Window
    {
        public DateTime StartUtc;
        public int Count;
    }

    private readonly TimeProvider _timeProvider;
    private readonly object _gate = new();
    private readonly MemoryCache _cache =
        new(new MemoryCacheOptions { SizeLimit = 100_000 });

    public LoginRequestCounter(TimeProvider timeProvider) => _timeProvider = timeProvider;

    public void Dispose() => _cache.Dispose();

    /// <summary>اگر درخواست در سقف باشد <c>null</c>؛ وگرنه مدت انتظار تا شروع پنجرهٔ بعدی.</summary>
    public TimeSpan? TryAcquire(string clientKey, FixedWindowLimitOptions limit)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var window = TimeSpan.FromSeconds(limit.WindowSeconds);

        lock (_gate)
        {
            var state = _cache.Get<Window>(clientKey);
            if (state is null || now - state.StartUtc >= window)
                state = new Window { StartUtc = now };

            if (state.Count >= limit.PermitLimit)
            {
                var remaining = state.StartUtc + window - now;
                return remaining > TimeSpan.Zero ? remaining : TimeSpan.FromSeconds(1);
            }

            state.Count++;
            _cache.Set(clientKey, state, new MemoryCacheEntryOptions
            {
                Size = 1,
                AbsoluteExpirationRelativeToNow = window + TimeSpan.FromMinutes(1)
            });

            return null;
        }
    }
}