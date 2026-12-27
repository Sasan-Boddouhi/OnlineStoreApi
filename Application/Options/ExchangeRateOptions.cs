namespace Application.Options;

/// <summary>
/// Phase 18 (Batch 118) — تنظیمات به‌روزرسانی خودکار نرخ ارز (لیر ترکیه، دلار، یورو).
/// ارائه‌دهنده پیش‌فرض <c>Manual</c> است؛ برای دریافت زنده از <c>Navasan</c> یا <c>CustomJson</c> استفاده کنید.
/// </summary>
public sealed class ExchangeRateOptions
{
    public const string SectionName = "ExchangeRates";

    /// <summary>فعال‌سازی سرویس پس‌زمینهٔ به‌روزرسانی نرخ ارز.</summary>
    public bool AutoRefreshEnabled { get; set; } = true;

    /// <summary>فاصلهٔ به‌روزرسانی بر حسب دقیقه (پیش‌فرض: ۵ دقیقه).</summary>
    public int RefreshIntervalMinutes { get; set; } = 5;

    /// <summary>منبع نرخ ارز: <c>Manual</c> | <c>Navasan</c> | <c>CustomJson</c>.</summary>
    public string Provider { get; set; } = "Manual";

    /// <summary>آدرس سرویس نوسان (مثلاً http://api.navasan.tech/latest/).</summary>
    public string NavasanBaseUrl { get; set; } = "http://api.navasan.tech/latest/";

    /// <summary>کلید API سرویس نوسان (در محیط تولید از متغیر محیطی خوانده شود).</summary>
    public string? NavasanApiKey { get; set; }

    /// <summary>کلیدهای JSON در خروجی نوسان برای هر ارز (معمولاً try، usd، eur).</summary>
    public Dictionary<string, string> NavasanSymbolMap { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TRY"] = "try",
        ["USD"] = "usd",
        ["EUR"] = "eur"
    };

    /// <summary>آدرس دلخواه برای منبع JSON سفارشی (مثلاً wrapper اختصاصی TGJU یا AlanChand).</summary>
    public string? CustomJsonUrl { get; set; }

    /// <summary>هدر اختیاری احراز هویت برای منبع سفارشی (مثلاً X-API-Key یا Authorization).</summary>
    public string? CustomAuthHeaderName { get; set; }
    public string? CustomAuthHeaderValue { get; set; }

    /// <summary>واحد اعداد دریافتی از منبع JSON سفارشی: <c>Toman</c> یا <c>Rial</c>.</summary>
    public string CustomJsonUnit { get; set; } = "Toman";

    /// <summary>نگاشت کد ارز به مسیر نقطه‌ای در JSON سفارشی (مثلاً TRY -> rates.TRY.sell).</summary>
    public Dictionary<string, string> CustomJsonPaths { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TRY"] = "try.value",
        ["USD"] = "usd.value",
        ["EUR"] = "eur.value"
    };

    /// <summary>سقف مجاز جهش ناگهانی در هر چرخهٔ به‌روزرسانی (%) برای رد کردن پاسخ معیوب API.</summary>
    public decimal MaxChangePercentPerRefresh { get; set; } = 20m;

    /// <summary>پس از چند دقیقه نبود به‌روزرسانی موفق، نرخ «کهنه» (Stale) علامت بخورد.</summary>
    public int StaleAfterMinutes { get; set; } = 30;

    /// <summary>مهلت زمانی تماس HTTP با ارائه‌دهندهٔ نرخ ارز (ثانیه).</summary>
    public int HttpTimeoutSeconds { get; set; } = 8;

    /// <summary>نرخ‌های پیش‌فرض اولیه برای راه‌اندازی اولیه قبل از اولین همگام‌سازی یا ورود دستی ادمین (ریال).</summary>
    public Dictionary<string, decimal> SeedMarketRatesRial { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TRY"] = 0m,
        ["USD"] = 0m,
        ["EUR"] = 0m
    };
}