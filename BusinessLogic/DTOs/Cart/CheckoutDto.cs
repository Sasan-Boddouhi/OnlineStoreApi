namespace BusinessLogic.DTOs.Cart
{
    /// <summary>
    /// اطلاعات لازم برای تبدیل سبد به سفارش.
    /// آدرس حمل فقط اینجا اجباری می‌شود، نه هنگام افزودن به سبد.
    /// </summary>
    public class CheckoutDto
    {
        /// <summary>
        /// Batch 63: آدرس ذخیره‌شدهٔ کاربر. اگر داده شود، مالکیت آن سنجیده و بخش‌های آدرس از همان
        /// ردیف snapshot می‌شوند؛ فیلدهای متنی زیر فقط برای کلاینت‌هایی است که آدرس ذخیره‌شده ندارند.
        /// </summary>
        public int? AddressId { get; set; }

        public string ShippingFullName { get; set; } = null!;
        public string ShippingAddress { get; set; } = null!;
        public string ShippingPhoneNumber { get; set; } = null!;

        /// <summary>Batch 62: بخش‌های آدرس که روی سفارش snapshot می‌شوند (اختیاری).</summary>
        public string? ShippingProvince { get; set; }
        public string? ShippingCity { get; set; }
        public string? ShippingPostalCode { get; set; }

        /// <summary>Batch 62: یادداشت اختیاری مشتری.</summary>
        public string? CustomerNote { get; set; }

        public string? Description { get; set; }
        public string? CouponCode { get; set; }
        public int? ShippingMethodId { get; set; }
        /// <summary>Phase 17 (Batch 103): شناسهٔ استان مقصد در صورت واردکردن دستی آدرس (اختیاری؛ وقتی AddressId داده شود از شهر آدرس خوانده می‌شود).</summary>
        public int? ProvinceId { get; set; }
        /// <summary>Phase 17 (Batch 105): اگر true باشد موجودی کیف پول مشتری در همین سفارش مصرف می‌شود.</summary>
        public bool UseWalletBalance { get; set; }
        /// <summary>Phase 17 (Batch 108): روش پرداخت (پیش‌فرض OnlineGateway؛ در صورت فعال‌بودن در تنظیمات، CashOnDelivery یا BankTransfer).</summary>
        public Application.Entities.OrderPaymentMethod PaymentMethod { get; set; } = Application.Entities.OrderPaymentMethod.OnlineGateway;
        public string? IdempotencyKey { get; set; }
    }
}