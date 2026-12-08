namespace BusinessLogic.Services.Interfaces;

/// <summary>
/// Batch 47 (SEC-03): کندسازی تلاش‌های رمز به‌ازای (شماره، IP) با تأخیر رو به رشد، به‌جای قفل کردن خود حساب.
/// کلید شماره همیشه شکل استاندارد است (یا خود ورودی اگر شماره قابل نرمال‌سازی نباشد)، حساب داشته باشد یا نه.
/// </summary>
public interface ILoginThrottle
{
    /// <summary>اگر این (شماره، IP) یا این شماره در کل فعلاً باید صبر کند، مدت باقی‌مانده؛ وگرنه null.</summary>
    TimeSpan? GetRetryAfter(string phoneKey, string? clientIp);

    /// <summary>یک رمز نادرست برای این (شماره، IP) و برای شماره در کل.</summary>
    void RecordFailure(string phoneKey, string? clientIp);

    /// <summary>رمز درست ثابت شد: شمارش همین (شماره، IP) و شمارش کل شماره پاک می‌شود.</summary>
    void RecordSuccess(string phoneKey, string? clientIp);
}
