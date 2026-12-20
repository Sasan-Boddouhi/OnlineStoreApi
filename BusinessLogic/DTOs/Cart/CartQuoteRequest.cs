namespace BusinessLogic.DTOs.Cart
{
    /// <summary>
    /// Batch 63 — ورودی پیش‌فاکتور سبد: فقط کوپن و روش ارسال.
    /// هیچ چیزی ذخیره، رزرو یا مصرف نمی‌شود؛ اعداد همان اعدادی هستند که checkout ثبت می‌کند.
    /// </summary>
    public class CartQuoteRequest
    {
        public string? CouponCode { get; set; }
        public int? ShippingMethodId { get; set; }
        /// <summary>Phase 17 (Batch 103): شناسهٔ استان مقصد برای محاسبهٔ تعرفهٔ استانی ارسال (اختیاری).</summary>
        public int? ProvinceId { get; set; }
    }
}