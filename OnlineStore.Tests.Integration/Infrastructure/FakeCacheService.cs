using System.Collections.Concurrent;
using Application.Interfaces;

namespace OnlineStore.Tests.Integration.Infrastructure;

public class FakeCacheService : ICacheService
{
    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new();
    private readonly TimeProvider _timeProvider;

    public FakeCacheService(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) where T : class
    {
        if (_cache.TryGetValue(key, out var entry))
        {
            if (entry.ExpiresAtUtc is null || entry.ExpiresAtUtc > _timeProvider.GetUtcNow().UtcDateTime)
                return Task.FromResult(entry.Value as T);

            _cache.TryRemove(key, out _);
        }

        return Task.FromResult<T?>(null);
    }

    public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default) where T : class
    {
        DateTime? expiresAt = expiry.HasValue ? _timeProvider.GetUtcNow().UtcDateTime.Add(expiry.Value) : null;
        _cache[key] = new CacheEntry(value, expiresAt);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string key, CancellationToken ct = default)
    {
        _cache.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public void Clear() => _cache.Clear();

    private sealed record CacheEntry(object Value, DateTime? ExpiresAtUtc);
}
