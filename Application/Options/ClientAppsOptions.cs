namespace Application.Options;

/// <summary>
/// Batch 56 (SEC-13/16/17، CEO-06): تنظیمات کلاینت‌ها — BFF، نسخهٔ کمینهٔ اپ و آدرس به‌روزرسانی.
/// </summary>
public sealed class ClientAppsOptions
{
    public const string SectionName = "ClientApps";

    /// <summary>درگاه BFF (وب). اگر راز تنظیم شود، آدرس‌های X-Forwarded-For فقط با هدر درست پذیرفته می‌شوند.</summary>
    public BffOptions Bff { get; set; } = new();

    /// <summary>کمینهٔ نسخهٔ وب؛ خالی یعنی بدون بررسی.</summary>
    public string? MinimumWebVersion { get; set; }

    /// <summary>کمینهٔ نسخهٔ اندروید؛ خالی یعنی بدون بررسی.</summary>
    public string? MinimumAndroidVersion { get; set; }

    /// <summary>کمینهٔ نسخهٔ iOS؛ خالی یعنی بدون بررسی.</summary>
    public string? MinimumIosVersion { get; set; }

    public string? AndroidUpdateUrl { get; set; }
    public string? IosUpdateUrl { get; set; }
}

public sealed class BffOptions
{
    /// <summary>
    /// راز مشترک BFF. اگر خالی باشد، هدر X-Forwarded-For از پروکسی‌های مورد اعتماد مثل قبل پذیرفته می‌شود.
    /// اگر پر باشد، فقط درخواستی که هدر <see cref="HeaderName"/> با همین مقدار دارد آدرس فورواردی می‌گیرد؛
    /// بقیه با IP خود BFF در یک سبد می‌مانند.
    /// </summary>
    public string? Secret { get; set; }

    /// <summary>نام هدر راز BFF.</summary>
    public string HeaderName { get; set; } = "X-Bff-Secret";

    /// <summary>
    /// آدرس‌های BFF. خالی یعنی «هر پروکسی مورد اعتمادِ ForwardedHeaders یک BFF است» (استقرار تک‌BFF).
    /// </summary>
    public string[] TrustedProxies { get; set; } = Array.Empty<string>();
}