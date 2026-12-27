using Application.Entities;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.Store;

namespace BusinessLogic.Services.Interfaces;

/// <summary>
/// Phase 16 (Batch 94) — مدیریت تنظیمات پویای فروشگاه، حالت دوگانه (SingleVendor / Marketplace)
/// و پیشنهاد فروش مستقیم خودِ فروشگاه.
/// </summary>
public interface IStoreSettingsService
{
    Task<PublicStoreSettingsDto> GetSettingsAsync(CancellationToken cancellationToken = default);
    Task<StoreMode> GetStoreModeAsync(CancellationToken cancellationToken = default);
    Task<PublicStoreSettingsDto> UpdateSettingsAsync(UpdateStoreSettingsDto dto, CancellationToken cancellationToken = default);
    Task<Seller> EnsureDefaultStoreSellerAsync(CancellationToken cancellationToken = default);
    Task<StoreOfferDto> UpsertStoreOfferAsync(int productId, int variantId, UpsertStoreOfferDto dto, CancellationToken cancellationToken = default);
}