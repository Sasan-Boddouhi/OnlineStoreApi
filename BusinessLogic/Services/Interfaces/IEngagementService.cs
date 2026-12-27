using BusinessLogic.DTOs.Engagement;

namespace BusinessLogic.Services.Interfaces;

/// <summary>Phase 16 (Batch 98) — علاقه‌مندی‌ها (Wishlist) و اطلاع‌رسانی موجودشدن کالا (Back-in-Stock Alerts).</summary>
public interface IEngagementService
{
    Task<IReadOnlyList<WishlistItemDto>> GetMyWishlistAsync(int userId, CancellationToken cancellationToken = default);
    Task<WishlistItemDto> AddToWishlistAsync(int userId, int productId, CancellationToken cancellationToken = default);
    Task<bool> RemoveFromWishlistAsync(int userId, int productId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StockAlertSubscriptionDto>> GetMyStockAlertsAsync(int userId, CancellationToken cancellationToken = default);
    Task<StockAlertSubscriptionDto> SubscribeStockAlertAsync(int? userId, int variantId, CreateStockAlertDto? dto, CancellationToken cancellationToken = default);
    Task<bool> UnsubscribeStockAlertAsync(int userId, int variantId, CancellationToken cancellationToken = default);
}