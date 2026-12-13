namespace BusinessLogic.Services.Interfaces;

/// <summary>
/// پاک‌سازی سفارش‌های در انتظار (Pending) که مهلت پرداختشان گذشته است.
/// منطق دامنه از <c>BackgroundService</c> جداست تا بدون بالا آوردن هاست تست شود (ARC-09).
/// </summary>
public interface IAbandonedOrderSweeper
{
    Task<int> SweepAsync(CancellationToken cancellationToken = default);

    Task<int> SweepAsync(DateTime utcNow, CancellationToken cancellationToken = default);
}
