using Application.Entities;

namespace BusinessLogic.DTOs.Product;

/// <summary>
/// Phase 16 (Batch 94) — ثبت یا ویرایش سریع قیمت و موجودی یک تنوع محصول برای خودِ فروشگاه
/// (بدون نیاز به ثبت‌نام فروشنده یا KYC؛ مناسب حالت تک‌فروشنده و مدیریت مستقیم کاتالوگ).
/// </summary>
public sealed class UpsertStoreOfferDto
{
    public decimal Price { get; set; }
    public SellerProductStatus Status { get; set; } = SellerProductStatus.Active;

    /// <summary>اختیاری: مقدار موجودی برای افزودن به انبار پیش‌فرض (یا انبار مشخص‌شده).</summary>
    public decimal? AddedQuantity { get; set; }

    /// <summary>اختیاری: شناسهٔ انبار هدف؛ در صورت خالی بودن از انبار پلتفرم استفاده می‌شود.</summary>
    public int? WarehouseId { get; set; }
}

/// <summary>Phase 16 (Batch 94) — نتیجهٔ ثبت یا ویرایش پیشنهاد فروش مستقیم فروشگاه.</summary>
public sealed class StoreOfferDto
{
    public int ListingId { get; set; }
    public int SellerId { get; set; }
    public int ProductId { get; set; }
    public int VariantId { get; set; }
    public decimal Price { get; set; }
    public SellerProductStatus Status { get; set; }
    public decimal AvailableQuantity { get; set; }
}