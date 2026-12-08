using Microsoft.Extensions.Options;

namespace Application.Options;

/// <summary>
/// Batch 47 (SEC-03): کندسازی ورود به‌جای قفل سخت ۱۵ دقیقه‌ای حساب (<c>LoginThrottle:*</c>).
/// <para>
/// شمارش خطا برای هر (شماره، IP) است: پس از <see cref="FreeFailuresPerPhoneAndIp"/> خطا، هر تلاش بعدی از همان IP برای همان
/// شماره باید صبر کند و فاصله با هر خطای تازه دو برابر می‌شود (از <see cref="BaseDelaySeconds"/> تا سقف <see cref="MaxDelaySeconds"/>).
/// پس پنج رمز نادرست از IP «الف» ورود درست از IP «ب» را نمی‌بندد. یک سقف دوم برای هر شماره از همهٔ IPها
/// (<see cref="FreeFailuresPerPhone"/>) جلوی حدس توزیع‌شده را می‌گیرد. شمارهٔ ناموجود دقیقاً همین‌طور شمرده می‌شود
/// (بدون نشانهٔ وجود حساب). خطاهای قدیمی‌تر از <see cref="FailureWindowMinutes"/> فراموش می‌شوند و ورود موفق شمارش را پاک می‌کند.
/// </para>
/// وضعیت در حافظهٔ همین فرایند است (استقرار تک‌گره، N19)؛ با راه‌اندازی دوباره پاک می‌شود.
/// </summary>
public sealed class LoginThrottleOptions
{
    public const string SectionName = "LoginThrottle";

    public int FreeFailuresPerPhoneAndIp { get; set; } = 5;

    public int FreeFailuresPerPhone { get; set; } = 20;

    public int BaseDelaySeconds { get; set; } = 30;

    public int MaxDelaySeconds { get; set; } = 900;

    public int FailureWindowMinutes { get; set; } = 60;

    /// <summary>سقف کلیدهای نگه‌داشته در حافظه (ضد پر کردن حافظه با شماره‌های تصادفی).</summary>
    public int MaxTrackedKeys { get; set; } = 100_000;

    /// <summary>خطاهای پیکربندی؛ فهرست خالی یعنی معتبر.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (FreeFailuresPerPhoneAndIp is < 1 or > 100)
            errors.Add("LoginThrottle:FreeFailuresPerPhoneAndIp must be between 1 and 100.");
        if (FreeFailuresPerPhone < FreeFailuresPerPhoneAndIp)
            errors.Add("LoginThrottle:FreeFailuresPerPhone must not be lower than LoginThrottle:FreeFailuresPerPhoneAndIp.");
        if (BaseDelaySeconds is < 1 or > 3600)
            errors.Add("LoginThrottle:BaseDelaySeconds must be between 1 and 3600.");
        if (MaxDelaySeconds < BaseDelaySeconds || MaxDelaySeconds > 86400)
            errors.Add("LoginThrottle:MaxDelaySeconds must be between LoginThrottle:BaseDelaySeconds and 86400.");
        if (FailureWindowMinutes is < 1 or > 10080)
            errors.Add("LoginThrottle:FailureWindowMinutes must be between 1 and 10080.");
        if (MaxTrackedKeys < 1000)
            errors.Add("LoginThrottle:MaxTrackedKeys must be at least 1000.");
        return errors;
    }
}

/// <summary>Batch 47: خطاهای <see cref="LoginThrottleOptions"/> با نام کلید در پیام راه‌اندازی را متوقف می‌کنند.</summary>
public sealed class LoginThrottleOptionsValidator : IValidateOptions<LoginThrottleOptions>
{
    public ValidateOptionsResult Validate(string? name, LoginThrottleOptions options)
    {
        var errors = options.Validate();
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
