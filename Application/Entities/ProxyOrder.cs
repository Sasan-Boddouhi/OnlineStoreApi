using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities;

/// <summary>چرخهٔ عمر سفارش خرید با لینک از خارج (ترکیه / بین‌المللی).</summary>
public enum ProxyOrderStatus
{
    AwaitingPayment = 0,
    ReceiptSubmitted = 1,
    AdjustmentRequired = 2,
    PaymentConfirmed = 3,
    Purchasing = 4,
    PurchasedFromSource = 5,
    InTransitToIran = 6,
    ArrivedInIran = 7,
    ShippedDomestic = 8,
    Delivered = 9,
    Rejected = 10,
    Cancelled = 11,
    Refunded = 12
}

/// <summary>تنظیمات ماژول خرید از خارج (تک‌ردیف، <see cref="SingletonId"/> = 1).</summary>
[Table("ProxyOrderSettings")]
public class ProxyOrderSettings : AuditableEntity
{
    public const int SingletonId = 1;

    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; set; } = SingletonId;

    [Required]
    [MaxLength(100)]
    public string AllowedCurrenciesCsv { get; set; } = "TRY,USD,EUR";

    /// <summary>درصد کارمزد خرید و واسطه‌گری روی معادل ریالی کالا.</summary>
    [Column(TypeName = "decimal(5,2)")]
    public decimal DefaultServiceFeePercent { get; set; } = 12.0m;

    /// <summary>حداقل کارمزد ثابت برای هر سفارش (ریال کامل).</summary>
    [Column(TypeName = "decimal(18,0)")]
    public decimal MinServiceFeeRial { get; set; } = 500_000m;

    /// <summary>هزینهٔ پایهٔ برآوردی حمل بین‌المللی هر بسته (ریال کامل).</summary>
    [Column(TypeName = "decimal(18,0)")]
    public decimal EstimatedShippingBaseRial { get; set; } = 2_000_000m;

    /// <summary>هزینهٔ حمل بین‌المللی به ازای هر کیلوگرم (ریال کامل).</summary>
    [Column(TypeName = "decimal(18,0)")]
    public decimal InternationalShippingPerKgRial { get; set; } = 3_500_000m;

    /// <summary>گام گرد کردن مبلغ نهایی قابل کارت‌به‌کارت به بالا (ریال؛ پیش‌فرض ۱۰٬۰۰۰ ریال = ۱٬۰۰۰ تومان).</summary>
    [Column(TypeName = "decimal(18,0)")]
    public decimal CardToCardRoundingStepRial { get; set; } = 10_000m;

    /// <summary>مدت اعتبار قفل نرخ ارز و پیش‌فاکتور (دقیقه).</summary>
    public int QuoteExpiryMinutes { get; set; } = 30;

    /// <summary>فعال‌سازی حدس خودکار عنوان/تصویر/قیمت از لینک محصول (با محافظت کامل SSRF و بدون دورزدن کپچا).</summary>
    public bool EnableUrlPriceDetection { get; set; } = true;

    /// <summary>فهرست اختیاری دامنه‌های مجاز (با کاما جدا شده). خالی یعنی همهٔ دامنه‌های عمومی https/http مجازند.</summary>
    [MaxLength(1000)]
    public string? AllowedDomainsCsv { get; set; }

    public int EstimatedDeliveryDaysMin { get; set; } = 14;
    public int EstimatedDeliveryDaysMax { get; set; } = 28;

    [MaxLength(2000)]
    public string? TermsAndDisclaimer { get; set; }

    public DateTime UpdatedAtUtc { get; set; }

    [Timestamp]
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

/// <summary>سفارش خرید از سایت خارجی با لینک مشتری (مدل مشابه مالتینا / خرید از ترکیه).</summary>
[Table("ProxyOrder")]
public class ProxyOrder : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int ProxyOrderId { get; set; }

    [Required]
    [MaxLength(32)]
    public string OrderNumber { get; set; } = string.Empty;

    [Required]
    public int UserId { get; set; }

    [ForeignKey(nameof(UserId))]
    public virtual User User { get; set; } = null!;

    public ProxyOrderStatus Status { get; set; } = ProxyOrderStatus.AwaitingPayment;

    // -------- مشخصات محصول درخواستی --------
    [Required]
    [MaxLength(1000)]
    public string ProductUrl { get; set; } = null!;

    [Required]
    [MaxLength(150)]
    public string StoreDomain { get; set; } = null!;

    [MaxLength(250)]
    public string? ProductTitle { get; set; }

    [MaxLength(1000)]
    public string? ProductImageUrl { get; set; }

    [MaxLength(80)]
    public string? SelectedSize { get; set; }

    [MaxLength(80)]
    public string? SelectedColor { get; set; }

    [MaxLength(1000)]
    public string? CustomerNotes { get; set; }

    public int Quantity { get; set; } = 1;

    /// <summary>وزن تخمینی کل سفارش بر حسب گرم (برای برآورد هزینهٔ حمل بین‌المللی).</summary>
    public int EstimatedWeightGrams { get; set; } = 500;

    // -------- محاسبه و قفل نرخ در سمت سرور --------
    [Required]
    [MaxLength(10)]
    public string CurrencyCode { get; set; } = "TRY";

    [Column(TypeName = "decimal(18,2)")]
    public decimal UnitForeignPrice { get; set; }

    [Column(TypeName = "decimal(18,0)")]
    public decimal LockedRateRial { get; set; }

    [Required]
    [MaxLength(50)]
    public string RateSource { get; set; } = "Manual";

    public DateTime RateLockedAtUtc { get; set; }

    public DateTime QuoteExpiresAtUtc { get; set; }

    [Column(TypeName = "decimal(18,0)")]
    public decimal ItemsRial { get; set; }

    [Column(TypeName = "decimal(18,0)")]
    public decimal ServiceFeeRial { get; set; }

    [Column(TypeName = "decimal(18,0)")]
    public decimal EstimatedShippingRial { get; set; }

    [Column(TypeName = "decimal(18,0)")]
    public decimal TotalPayableRial { get; set; }

    /// <summary>مبلغ نهایی اصلاح‌شده توسط ادمین (در صورت اختلاف قیمت واقعی یا وزن در سایت مبدأ).</summary>
    [Column(TypeName = "decimal(18,0)")]
    public decimal? FinalTotalPayableRial { get; set; }

    [MaxLength(500)]
    public string? AdjustmentReason { get; set; }

    [Column(TypeName = "decimal(18,0)")]
    public decimal PaidAmountRial { get; set; }

    [Column(TypeName = "decimal(18,0)")]
    public decimal RefundedAmountRial { get; set; }

    // -------- رسید کارت‌به‌کارت (فایل خصوصی خارج از wwwroot) --------
    [MaxLength(120)]
    public string? BankTransferReceiptReference { get; set; }

    [MaxLength(500)]
    public string? BankTransferReceiptUrl { get; set; }

    public DateTime? ReceiptSubmittedAtUtc { get; set; }

    public DateTime? PaymentConfirmedAtUtc { get; set; }

    public int? PaymentConfirmedByUserId { get; set; }

    // -------- ارسال داخل ایران (snapshot) --------
    [Required]
    [MaxLength(150)]
    public string ShippingFullName { get; set; } = null!;

    [Required]
    [MaxLength(500)]
    public string ShippingAddress { get; set; } = null!;

    [Required]
    [MaxLength(20)]
    public string ShippingPhoneNumber { get; set; } = null!;

    [MaxLength(100)]
    public string? ShippingProvince { get; set; }

    [MaxLength(100)]
    public string? ShippingCity { get; set; }

    [MaxLength(20)]
    public string? ShippingPostalCode { get; set; }

    // -------- خرید دستی توسط ادمین و رهگیری ارسال --------
    [MaxLength(120)]
    public string? SourceOrderReference { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal? ActualForeignCost { get; set; }

    [MaxLength(120)]
    public string? InternationalTrackingCode { get; set; }

    [MaxLength(100)]
    public string? DomesticCarrier { get; set; }

    [MaxLength(120)]
    public string? DomesticTrackingCode { get; set; }

    [MaxLength(120)]
    public string? RefundReference { get; set; }

    [MaxLength(1000)]
    public string? AdminNotes { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    [Timestamp]
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public virtual ICollection<ProxyOrderStatusHistory> StatusHistory { get; set; } = new List<ProxyOrderStatusHistory>();

    /// <summary>مبلغ مؤثر قابل پرداخت (اگر ادمین اصلاح کرده باشد مبلغ نهایی، وگرنه برآورد قفل‌شده).</summary>
    [NotMapped]
    public decimal EffectivePayableRial => FinalTotalPayableRial ?? TotalPayableRial;

    /// <summary>ماندهٔ قابل پرداخت به ریال (در صورت اصلاح قیمت رو به بالا پس از کسر برگشتی‌ها).</summary>
    [NotMapped]
    public decimal RemainingDueRial => Math.Max(0m, EffectivePayableRial - Math.Max(0m, PaidAmountRial - RefundedAmountRial));
}

/// <summary>تاریخچهٔ تغییر وضعیت سفارش خرید از خارج.</summary>
[Table("ProxyOrderStatusHistory")]
public class ProxyOrderStatusHistory
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long ProxyOrderStatusHistoryId { get; set; }

    [Required]
    public int ProxyOrderId { get; set; }

    [ForeignKey(nameof(ProxyOrderId))]
    public virtual ProxyOrder ProxyOrder { get; set; } = null!;

    public ProxyOrderStatus FromStatus { get; set; }
    public ProxyOrderStatus ToStatus { get; set; }

    public int? ChangedByUserId { get; set; }

    [MaxLength(500)]
    public string? Note { get; set; }

    public DateTime ChangedAtUtc { get; set; }
}