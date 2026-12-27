namespace BusinessLogic.DTOs.Order;

/// <summary>
/// Phase 17 (Batch 112): ورودی ثبت ارسال سفارش توسط ادمین (قابل استفاده در هر دو حالت SingleVendor و Marketplace).
/// </summary>
public sealed class ShipOrderRequest
{
    public string? CarrierName { get; set; }
    public string? TrackingNumber { get; set; }

    /// <summary>
    /// اختیاری: اگر مشخص شود فقط همین بسته ارسال می‌شود؛ در غیر این صورت همهٔ بسته‌های آمادهٔ ارسالِ سفارش ارسال می‌شوند.
    /// </summary>
    public int? OrderSellerGroupId { get; set; }
}