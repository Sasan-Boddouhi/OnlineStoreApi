namespace Application.Options;

/// <summary>Batch 92 (FP 38) — تنظیمات ارسال‌کنندهٔ پیام‌های صف خروجی (Notification Outbox).</summary>
public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    public bool Enabled { get; set; } = true;

    /// <summary>فاصلهٔ هر اسکن صف (ثانیه).</summary>
    public int PollIntervalSeconds { get; set; } = 10;

    /// <summary>حداکثر تعداد پیام در هر نوبت ارسال.</summary>
    public int BatchSize { get; set; } = 25;

    /// <summary>حداکثر تلاش پیش از انتقال پیام به وضعیت Failed.</summary>
    public int MaxAttempts { get; set; } = 5;

    /// <summary>نام منبع قفل <c>sp_getapplock</c> برای تک‌نسخه‌بودن ارسال در محیط چند-replica.</summary>
    public string AppLockResource { get; set; } = "OnlineStore.NotificationOutboxDispatcher";
}