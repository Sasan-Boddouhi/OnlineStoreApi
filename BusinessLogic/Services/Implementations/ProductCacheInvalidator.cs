using Application.Interfaces;

namespace BusinessLogic.Services.Implementations;

/// <summary>Phase 17 (Batch 116): ابطال متمرکز کش فهرست و جزئیات محصول.</summary>
internal static class ProductCacheInvalidator
{
    public const string VersionKey = "products:version";
    private static readonly TimeSpan VersionTtl = TimeSpan.FromDays(7);

    public static async Task InvalidateAllAsync(ICacheService? cache, CancellationToken cancellationToken)
    {
        if (cache is null)
            return;

        await cache.SetAsync(VersionKey, Guid.NewGuid().ToString("N"), VersionTtl, cancellationToken);
    }

    public static async Task InvalidateProductAsync(ICacheService? cache, int? productId, CancellationToken cancellationToken)
    {
        if (cache is null)
            return;

        await cache.SetAsync(VersionKey, Guid.NewGuid().ToString("N"), VersionTtl, cancellationToken);
        if (productId.HasValue && productId.Value > 0)
            await cache.RemoveAsync($"products:{productId.Value}", cancellationToken);
    }
}