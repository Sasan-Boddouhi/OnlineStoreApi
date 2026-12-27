using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities;

/// <summary>
/// Phase 16 (Batch 94) — حالت عملیاتی فروشگاه.
/// <list type="bullet">
/// <item><see cref="SingleVendor"/>: فروشگاه تک‌فروشنده؛ مسیرهای مارکت‌پلیس/فروشندگان بسته و فروش روی فروشندهٔ پیش‌فرض فروشگاه انجام می‌شود.</item>
/// <item><see cref="Marketplace"/>: مارکت‌پلیس چندفروشنده با ثبت‌نام فروشندگان، KYC، کمیسیون و تسویه‌حساب.</item>
/// </list>
/// </summary>
public enum StoreMode
{
    SingleVendor = 0,
    Marketplace = 1
}

/// <summary>
/// Phase 16 (Batch 94) — تنظیمات پویا و هویت بصری فروشگاه (تک‌ردیف، <see cref="SingletonId"/> = 1).
/// برای عرضهٔ White-Label هر استقرار می‌تواند برند، رنگ، اطلاعات تماس، نماد اعتماد، آستانهٔ ارسال رایگان و حالت فروشگاه را بدون استقرار مجدد تنظیم کند.
/// </summary>
[Table("StoreSettings")]
public class StoreSettings : AuditableEntity
{
    public const int SingletonId = 1;

    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; set; } = SingletonId;

    /// <summary>حالت فروشگاه (پیش‌فرض: Marketplace برای سازگاری کامل با استقرارهای پیشین).</summary>
    public StoreMode StoreMode { get; set; } = StoreMode.Marketplace;

    [Required]
    [MaxLength(150)]
    public string StoreName { get; set; } = "فروشگاه آنلاین";

    [MaxLength(300)]
    public string? Tagline { get; set; }

    [MaxLength(500)]
    public string? LogoUrl { get; set; }

    [MaxLength(500)]
    public string? FaviconUrl { get; set; }

    [MaxLength(20)]
    public string? PrimaryColor { get; set; }

    [MaxLength(20)]
    public string? SecondaryColor { get; set; }

    [MaxLength(30)]
    public string? SupportPhone { get; set; }

    [MaxLength(200)]
    public string? SupportEmail { get; set; }

    [MaxLength(500)]
    public string? Address { get; set; }

    [MaxLength(2000)]
    public string? EnamadHtml { get; set; }

    [MaxLength(2000)]
    public string? SocialLinksJson { get; set; }

    [MaxLength(200)]
    public string? SeoTitle { get; set; }

    [MaxLength(500)]
    public string? SeoDescription { get; set; }

    /// <summary>آستانهٔ ارسال رایگان (ریال). null یا ۰ یعنی غیرفعال.</summary>
    [Column(TypeName = "decimal(18,0)")]
    public decimal? FreeShippingThresholdRial { get; set; }

    [Required]
    [MaxLength(30)]
    public string CurrencyLabel { get; set; } = "ریال";

    /// <summary>Phase 17 (Batch 108): فعال‌سازی پرداخت در محل (COD).</summary>
    public bool EnableCod { get; set; } = false;

    /// <summary>Phase 17 (Batch 108): فعال‌سازی پرداخت کارت‌به‌کارت / واریز بانکی با تأیید ادمین.</summary>
    public bool EnableBankTransfer { get; set; } = false;

    /// <summary>Phase 17 (Batch 108): شماره کارت، شبا و راهنمای واریز برای پرداخت کارت‌به‌کارت.</summary>
    [MaxLength(1000)]
    public string? BankTransferInstructions { get; set; }

    /// <summary>Phase 18 (Batch 118): فعال‌سازی ماژول خرید با لینک از خارج (ترکیه/بین‌المللی) و نمایش نرخ ارز.</summary>
    public bool EnableProxyOrders { get; set; } = false;

    public DateTime UpdatedAtUtc { get; set; }

    [Timestamp]
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}