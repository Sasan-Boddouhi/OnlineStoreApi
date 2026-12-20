using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities
{
    [Table("Coupon")]
    public class Coupon : AuditableEntity
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int CouponId { get; set; }

        [Required]
        [MaxLength(50)]
        public string Code { get; set; } = null!;

        [Column(TypeName = "decimal(5,2)")]
        public decimal DiscountPercentage { get; set; }

        /// <summary>Batch 72: نوع تخفیف؛ درصدی (پیش‌فرض) یا مبلغ ثابت.</summary>
        public CouponDiscountType DiscountType { get; set; } = CouponDiscountType.Percentage;

        /// <summary>Batch 72: مبلغ تخفیف ثابت (ریال کامل)؛ فقط وقتی <see cref="DiscountType"/> برابر FixedAmount است.</summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal? FixedAmount { get; set; }

        /// <summary>Batch 72: آغاز اعتبار؛ null یعنی از همان ابتدا معتبر است.</summary>
        public DateTime? StartsAtUtc { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal? MaxDiscountAmount { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal? MinOrderAmount { get; set; }

        public DateTime? ExpiresAtUtc { get; set; }

        public bool IsActive { get; set; } = true;

        public int? UsageLimit { get; set; }

        public int? UsageLimitPerUser { get; set; }

        public int UsedCount { get; set; } = 0;

        /// <summary>
        /// Batch 45 (تصمیم N5): چه کسی هزینهٔ تخفیف را می‌دهد. پیش‌فرض پلتفرم: تخفیف از سهم فروشنده کم نمی‌شود
        /// و کمیسیون روی جمع اقلام پیش از تخفیف حساب می‌شود. کوپن فروشنده: سهم تخفیف هر گروه از سهم همان فروشنده
        /// کم می‌شود و کمیسیون روی مبلغ پس از تخفیف است.
        /// </summary>
        public CouponFundingSource FundedBy { get; set; } = CouponFundingSource.Platform;

        /// <summary>Phase 17 (Batch 103): محدودکردن کوپن به یک دسته‌بندی (شامل زیرمجموعه‌ها). null یعنی همهٔ دسته‌ها.</summary>
        public int? CategoryId { get; set; }

        /// <summary>Phase 17 (Batch 103): محدودکردن کوپن به یک برند. null یعنی همهٔ برندها.</summary>
        public int? BrandId { get; set; }

        /// <summary>Phase 17 (Batch 103): محدودکردن کوپن به یک محصول مشخص. null یعنی همهٔ محصولات.</summary>
        public int? ProductId { get; set; }

        /// <summary>Phase 17 (Batch 103): اگر true باشد کوپن فقط برای اولین سفارش غیرلغوشدهٔ مشتری معتبر است.</summary>
        public bool FirstOrderOnly { get; set; } = false;

        [Timestamp]
        public byte[] RowVersion { get; set; } = new byte[8];
    }

    /// <summary>Batch 72: نوع تخفیف کوپن. در دیتابیس عدد ذخیره می‌شود (Percentage = 0).</summary>
    public enum CouponDiscountType
    {
        /// <summary>درصدی روی جمع اقلام (رفتار همهٔ کوپن‌های موجود).</summary>
        Percentage = 0,

        /// <summary>مبلغ ثابت ریالی؛ هرگز از جمع اقلام یا حداقل مبلغ درگاه بیشتر نمی‌شود.</summary>
        FixedAmount = 1
    }

    /// <summary>Batch 45: تأمین‌کنندهٔ هزینهٔ کوپن. در دیتابیس عدد ذخیره می‌شود (Platform = 0).</summary>
    public enum CouponFundingSource
    {
        /// <summary>پلتفرم هزینهٔ تخفیف را می‌دهد (پیش‌فرض همهٔ کوپن‌های موجود).</summary>
        Platform = 0,

        /// <summary>فروشندهٔ هر گروه سهم تخفیف گروه خودش را می‌دهد.</summary>
        Seller = 1
    }
}