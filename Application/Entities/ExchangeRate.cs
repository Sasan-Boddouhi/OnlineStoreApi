using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities;

/// <summary>
/// Phase 18 (Batch 118) — نرخ ارز مؤثر (بر حسب ریال کامل) برای قیمت‌گذاری خرید از خارج.
/// فرمول نرخ مؤثر: اگر override دستی فعال و منقضی‌نشده باشد همان، وگرنه MarketRateRial × (1 + SpreadPercent/100) با گرد کردن رو به بالا.
/// </summary>
[Table("ExchangeRate")]
public class ExchangeRate : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int ExchangeRateId { get; set; }

    /// <summary>کد ایزوی ارز (مثلاً TRY، USD، EUR).</summary>
    [Required]
    [MaxLength(10)]
    public string CurrencyCode { get; set; } = null!;

    [Required]
    [MaxLength(50)]
    public string DisplayNameFa { get; set; } = null!;

    [Required]
    [MaxLength(10)]
    public string Symbol { get; set; } = null!;

    /// <summary>نرخ خام بازار (ریال کامل) دریافت‌شده از منبع زنده یا ثبت‌شده توسط ادمین.</summary>
    [Column(TypeName = "decimal(18,0)")]
    public decimal MarketRateRial { get; set; }

    /// <summary>درصد اسپرد/حاشیهٔ امن پلتفرم روی نرخ بازار (مثلاً ۲٫۵ برای پوشش نوسان لحظه‌ای).</summary>
    [Column(TypeName = "decimal(5,2)")]
    public decimal SpreadPercent { get; set; } = 2.0m;

    /// <summary>گام گرد کردن نرخ مؤثر به بالا (ریال؛ پیش‌فرض ۱۰۰۰ ریال = ۱۰۰ تومان).</summary>
    [Column(TypeName = "decimal(18,0)")]
    public decimal RoundingStepRial { get; set; } = 1_000m;

    /// <summary>نرخ دستی ادمین (اختیاری). در صورت تنظیم و عدم انقضا، بر نرخ زنده مقدم است.</summary>
    [Column(TypeName = "decimal(18,0)")]
    public decimal? ManualOverrideRateRial { get; set; }

    public DateTime? ManualOverrideExpiresAtUtc { get; set; }

    /// <summary>نرخ نهایی محاسبه‌شده که در پیش‌فاکتور و سفارش قفل می‌شود (ریال کامل).</summary>
    [Column(TypeName = "decimal(18,0)")]
    public decimal EffectiveRateRial { get; set; }

    /// <summary>منبع آخرین نرخ (مثلاً Navasan، CustomJson، Manual).</summary>
    [Required]
    [MaxLength(50)]
    public string Source { get; set; } = "Manual";

    /// <summary>حداقل نرخ مجاز ایمنی (ریال؛ ۰ یعنی بدون کف).</summary>
    [Column(TypeName = "decimal(18,0)")]
    public decimal MinSafeRateRial { get; set; }

    /// <summary>حداکثر نرخ مجاز ایمنی (ریال؛ ۰ یعنی بدون سقف).</summary>
    [Column(TypeName = "decimal(18,0)")]
    public decimal MaxSafeRateRial { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime? LastSyncedAtUtc { get; set; }

    public DateTime? LastAttemptAtUtc { get; set; }

    [MaxLength(300)]
    public string? LastSyncError { get; set; }

    public DateTime UpdatedAtUtc { get; set; }

    [Timestamp]
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public decimal ComputeEffectiveRate(DateTime nowUtc)
    {
        decimal raw;
        if (ManualOverrideRateRial is > 0m
            && (!ManualOverrideExpiresAtUtc.HasValue || ManualOverrideExpiresAtUtc.Value > nowUtc))
        {
            raw = ManualOverrideRateRial.Value;
        }
        else
        {
            raw = MarketRateRial * (1m + SpreadPercent / 100m);
        }

        if (raw <= 0m)
            return 0m;

        var step = RoundingStepRial > 0m ? RoundingStepRial : 1m;
        return Math.Ceiling(raw / step) * step;
    }

    public void Recalculate(DateTime nowUtc)
    {
        EffectiveRateRial = ComputeEffectiveRate(nowUtc);
        UpdatedAtUtc = nowUtc;
    }
}

/// <summary>تاریخچهٔ الحاقی تغییرات نرخ ارز برای نمودار، پایش نوسان و حسابرسی اختلاف‌های قیمتی.</summary>
[Table("ExchangeRateHistory")]
public class ExchangeRateHistory
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long ExchangeRateHistoryId { get; set; }

    [Required]
    [MaxLength(10)]
    public string CurrencyCode { get; set; } = null!;

    [Column(TypeName = "decimal(18,0)")]
    public decimal MarketRateRial { get; set; }

    [Column(TypeName = "decimal(18,0)")]
    public decimal EffectiveRateRial { get; set; }

    [Column(TypeName = "decimal(5,2)")]
    public decimal SpreadPercent { get; set; }

    [Required]
    [MaxLength(50)]
    public string Source { get; set; } = "Manual";

    public bool WasManualOverride { get; set; }

    public DateTime RecordedAtUtc { get; set; }
}