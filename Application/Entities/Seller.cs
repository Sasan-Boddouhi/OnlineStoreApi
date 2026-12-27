using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities
{
    /// <summary>
    /// پروفایل فروشگاه (Phase 2). نام کلاس «Seller» است، مفهوم «ShopProfile».
    /// رابطه ۱:۱ با User (UserId یکتاست) — منطبق با الگوی Customer؛ یک کاربر می‌تواند هم Customer باشد هم Seller.
    /// (UserType و ماژول Employee در Batch 73 حذف شدند.)
    /// </summary>
    [Table("Seller")]
    public class Seller : AuditableEntity
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int SellerId { get; set; }

        [Required]
        public int UserId { get; set; }

        [ForeignKey(nameof(UserId))]
        public virtual User User { get; set; } = null!;

        [Required]
        [MaxLength(150)]
        public string StoreName { get; set; } = null!;

        /// <summary>شناسه URL فروشگاه. یکتای غیرتهی؛ برای فروشندگان بدون اسلاگ NULL می‌ماند.</summary>
        [MaxLength(150)]
        public string? Slug { get; set; }

        [MaxLength(1000)]
        public string? Description { get; set; }

        public SellerStatus Status { get; set; } = SellerStatus.Pending;

        public bool IsActive { get; set; } = true;

        /// <summary>
        /// Phase 16 (Batch 94): فروشندهٔ پیش‌فرض خودِ فروشگاه برای حالت <see cref="StoreMode.SingleVendor"/>
        /// و مسیر سادهٔ ثبت قیمت/موجودی محصول. حداکثر یک فروشنده در کل دیتابیس می‌تواند این پرچم را داشته باشد.
        /// </summary>
        public bool IsStoreDefault { get; set; }

        /// <summary>
        /// Phase 3: نرخ کمیسیون اختصاصی فروشنده (درصد). null یعنی نرخ پیش‌فرض پلتفرم
        /// از <c>CommissionSettings:DefaultRate</c> خوانده شود.
        /// </summary>
        [Column(TypeName = "decimal(5,2)")]
        public decimal? CommissionRate { get; set; }

        // ---------------- Batch 50 (CEO-03): احراز هویت فروشنده (KYC) و حساب بانکی ----------------

        /// <summary>شخص حقیقی یا حقوقی؛ تعیین می‌کند کدام شناسه (کد ملی یا شناسهٔ شرکت) الزامی است.</summary>
        public SellerLegalType LegalType { get; set; } = SellerLegalType.Person;

        /// <summary>کد ملی صاحب فروشگاه (شخص حقیقی) — ۱۰ رقم با رقم کنترل معتبر.</summary>
        [MaxLength(10)]
        public string? NationalId { get; set; }

        /// <summary>شناسهٔ ملی شرکت (شخص حقوقی) — ۱۱ رقم.</summary>
        [MaxLength(11)]
        public string? CompanyId { get; set; }

        /// <summary>کد اقتصادی اختیاری (۱۰ تا ۱۲ رقم).</summary>
        [MaxLength(12)]
        public string? EconomicCode { get; set; }

        /// <summary>تلفن کاری فروشنده به شکل استاندارد 09xxxxxxxxx.</summary>
        [MaxLength(11)]
        public string? BusinessPhone { get; set; }

        /// <summary>
        /// وضعیت احراز هویت. فروشندگانی که پیش از Batch 50 تأیید شده بودند با مقدار
        /// <see cref="SellerKycStatus.ApprovedLegacy"/> مهاجرت می‌کنند و پیش از نخستین تسویه باید شبا ثبت کنند.
        /// </summary>
        public SellerKycStatus KycStatus { get; set; } = SellerKycStatus.NotSubmitted;

        public DateTime? KycSubmittedAtUtc { get; set; }

        public DateTime? KycReviewedAtUtc { get; set; }

        /// <summary>کاربر ادمینی که آخرین تصمیم KYC را گرفته است.</summary>
        public int? KycReviewedByUserId { get; set; }

        /// <summary>دلیل رد یا تعلیق (برای تأیید اختیاری).</summary>
        [MaxLength(500)]
        public string? KycReviewNote { get; set; }

        /// <summary>حساب بانکی فروشنده؛ پس از تأیید KYC وارسی می‌شود و تسویه بدون آن ممکن نیست.</summary>
        public virtual SellerBankAccount? BankAccount { get; set; }

        public virtual ICollection<SellerProduct> Listings { get; set; } = new HashSet<SellerProduct>();

        /// <summary>Phase 7: نظرات تأییدشده مبنای میانگین امتیاز فروشنده هستند.</summary>
        public virtual ICollection<SellerReview> Reviews { get; set; } = new HashSet<SellerReview>();

        // ---------------- Phase 9 (R33): کش امتیاز ----------------
        /// <summary>میانگین امتیاز نظرات تأییدشده (کش).</summary>
        public double AverageRating { get; set; }

        /// <summary>تعداد نظرات تأییدشده (کش).</summary>
        public int ReviewCount { get; set; }

        public virtual ICollection<Warehouse> Warehouses { get; set; } = new HashSet<Warehouse>();
        public virtual ICollection<OrderSellerGroup> OrderSellerGroups { get; set; } = new HashSet<OrderSellerGroup>();
        public virtual ICollection<SellerPayout> Payouts { get; set; } = new HashSet<SellerPayout>();
    }

    public enum SellerStatus
    {
        Pending = 0,
        Approved = 1,
        Suspended = 2,
        Rejected = 3
    }

    /// <summary>Batch 50: نوع شخصیت حقوقی فروشنده.</summary>
    public enum SellerLegalType
    {
        Person = 0,
        Company = 1
    }

    /// <summary>
    /// Batch 50: وضعیت احراز هویت فروشنده. <see cref="ApprovedLegacy"/> فقط برای دادهٔ پیش از Batch 50 است؛
    /// این فروشندگان پیش از نخستین تسویه باید شبا ثبت کنند و حسابشان وارسی شود.
    /// </summary>
    public enum SellerKycStatus
    {
        NotSubmitted = 0,
        Pending = 1,
        Approved = 2,
        Rejected = 3,
        Suspended = 4,
        ApprovedLegacy = 5
    }
}