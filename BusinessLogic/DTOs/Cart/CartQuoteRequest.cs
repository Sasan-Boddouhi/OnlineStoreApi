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
    }
}
