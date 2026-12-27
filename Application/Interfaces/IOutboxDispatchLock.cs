namespace Application.Interfaces;

/// <summary>
/// Batch 92 (FP 38) — قفل توزیع‌شده برای ارسال‌کنندهٔ Outbox تا در استقرار چند-replica
/// فقط یک نمونه در هر لحظه پیامک‌ها را بفرستد (روی SQL Server با <c>sp_getapplock</c>).
/// </summary>
public interface IOutboxDispatchLock
{
    /// <summary>
    /// تلاش بدون انتظار (<c>LockTimeout = 0</c>) برای گرفتن قفل منبع.
    /// اگر قفل گرفته شد، یک handle قابل آزادسازی برمی‌گرداند؛ وگرنه <c>null</c>.
    /// </summary>
    Task<IAsyncDisposable?> TryAcquireAsync(string resourceName, CancellationToken cancellationToken = default);
}