using System;

namespace BusinessLogic.DTOs.Coupon;

public class CouponDto
{
    public int CouponId { get; set; }
    public string Code { get; set; } = null!;
    public decimal DiscountPercentage { get; set; }
    /// <summary>Batch 72: نوع تخفیف — "Percentage" یا "FixedAmount".</summary>
    public Application.Entities.CouponDiscountType DiscountType { get; set; }
    /// <summary>Batch 72: مبلغ تخفیف ثابت (ریال کامل)؛ برای کوپن درصدی null است.</summary>
    public decimal? FixedAmount { get; set; }
    /// <summary>Batch 72: آغاز اعتبار؛ null یعنی بدون محدودیت آغاز.</summary>
    public DateTime? StartsAtUtc { get; set; }
    public decimal? MaxDiscountAmount { get; set; }
    public decimal? MinOrderAmount { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
    public bool IsActive { get; set; }
    public int? UsageLimit { get; set; }
    public int? UsageLimitPerUser { get; set; }
    public int UsedCount { get; set; }

    /// <summary>Batch 45: تأمین‌کنندهٔ هزینهٔ تخفیف — "Platform" (پیش‌فرض) یا "Seller". فقط خواندنی.</summary>
    public string FundedBy { get; set; } = string.Empty;

    /// <summary>Phase 17 (Batch 103): محدودیت دسته‌بندی کوپن (اختیاری).</summary>
    public int? CategoryId { get; set; }

    /// <summary>Phase 17 (Batch 103): محدودیت برند کوپن (اختیاری).</summary>
    public int? BrandId { get; set; }

    /// <summary>Phase 17 (Batch 103): محدودیت محصول کوپن (اختیاری).</summary>
    public int? ProductId { get; set; }

    /// <summary>Phase 17 (Batch 103): محدود به اولین سفارش مشتری.</summary>
    public bool FirstOrderOnly { get; set; }
}

public class CreateCouponDto
{
    public string Code { get; set; } = null!;
    public decimal DiscountPercentage { get; set; }
    /// <summary>Batch 72: پیش‌فرض Percentage تا بدنه‌های قدیمی بدون این فیلد معتبر بمانند.</summary>
    public Application.Entities.CouponDiscountType DiscountType { get; set; } = Application.Entities.CouponDiscountType.Percentage;
    /// <summary>Batch 72: برای کوپن FixedAmount الزامی و بزرگ‌تر از صفر.</summary>
    public decimal? FixedAmount { get; set; }
    public DateTime? StartsAtUtc { get; set; }
    public decimal? MaxDiscountAmount { get; set; }
    public decimal? MinOrderAmount { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
    public bool IsActive { get; set; } = true;
    public int? UsageLimit { get; set; }
    public int? UsageLimitPerUser { get; set; }
    public int? CategoryId { get; set; }
    public int? BrandId { get; set; }
    public int? ProductId { get; set; }
    public bool FirstOrderOnly { get; set; }
}

public class UpdateCouponDto
{
    public string Code { get; set; } = null!;
    public decimal DiscountPercentage { get; set; }
    /// <summary>Batch 72: پیش‌فرض Percentage تا بدنه‌های قدیمی بدون این فیلد معتبر بمانند.</summary>
    public Application.Entities.CouponDiscountType DiscountType { get; set; } = Application.Entities.CouponDiscountType.Percentage;
    /// <summary>Batch 72: برای کوپن FixedAmount الزامی و بزرگ‌تر از صفر.</summary>
    public decimal? FixedAmount { get; set; }
    public DateTime? StartsAtUtc { get; set; }
    public decimal? MaxDiscountAmount { get; set; }
    public decimal? MinOrderAmount { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
    public bool IsActive { get; set; }
    public int? UsageLimit { get; set; }
    public int? UsageLimitPerUser { get; set; }
    public int? CategoryId { get; set; }
    public int? BrandId { get; set; }
    public int? ProductId { get; set; }
    public bool FirstOrderOnly { get; set; }
}