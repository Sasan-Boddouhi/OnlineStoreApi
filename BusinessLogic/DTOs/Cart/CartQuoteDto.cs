namespace BusinessLogic.DTOs.Cart
{
    /// <summary>
    /// Batch 63 — پیش‌فاکتور سبد.
    ///
    /// همان مبالغی که checkout روی سفارش می‌نویسد (جمع اقلام، تخفیف، ارسال و مبلغ قابل پرداخت)، بدون
    /// ساخت سفارش، رزرو موجودی یا مصرف کوپن. اقلام با قیمت فعلی Listing گزارش می‌شوند.
    /// </summary>
    public class CartQuoteDto
    {
        public int CartId { get; set; }
        public List<CartItemDto> Items { get; set; } = new();
        public int TotalItems { get; set; }

        /// <summary>جمع اقلام پیش از تخفیف و ارسال (ریال کامل).</summary>
        public decimal ItemsTotal { get; set; }

        /// <summary>تخفیف نهایی پس از سقف کوپن و کمترین مبلغ قابل پرداخت درگاه.</summary>
        public decimal DiscountAmount { get; set; }

        /// <summary>آیا تخفیف برای نگه‌داشتن کمترین مبلغ قابل پرداخت کاهش یافت؟</summary>
        public bool DiscountCappedByMinimumPayable { get; set; }

        /// <summary>جمع هزینهٔ ارسال همهٔ بسته‌ها (هر فروشنده یک بسته).</summary>
        public decimal ShippingTotal { get; set; }

        /// <summary>مبلغی که مشتری می‌پردازد = ItemsTotal − DiscountAmount + ShippingTotal.</summary>
        public decimal PayableTotal { get; set; }

        /// <summary>Phase 17 (Batch 105): موجودی فعلی کیف پول کاربر جاری (ریال).</summary>
        public decimal WalletBalanceRial { get; set; }

        /// <summary>Phase 17 (Batch 105): مبلغی که در صورت انتخاب کیف پول از اعتبار کاربر کسر می‌شود.</summary>
        public decimal WalletDeductionRial { get; set; }

        /// <summary>Phase 17 (Batch 105): مبلغ باقی‌ماندهٔ قابل پرداخت از طریق درگاه بانکی.</summary>
        public decimal GatewayPayableRial { get; set; }

        public int? ShippingMethodId { get; set; }
        public string? CouponCode { get; set; }
        public bool CouponApplied { get; set; }

        /// <summary>تفکیک مشتری‌پسند هر فروشنده (بدون کمیسیون یا سهم فروشنده).</summary>
        public List<CartQuoteGroupDto> Groups { get; set; } = new();
    }

    /// <summary>Batch 63 — یک بسته/فروشنده در پیش‌فاکتور؛ فقط اعدادی که مشتری می‌پردازد.</summary>
    public class CartQuoteGroupDto
    {
        public int SellerId { get; set; }
        public string SellerStoreName { get; set; } = string.Empty;
        public decimal SubTotal { get; set; }
        public decimal DiscountAmount { get; set; }
        public decimal ShippingAmount { get; set; }
    }
}