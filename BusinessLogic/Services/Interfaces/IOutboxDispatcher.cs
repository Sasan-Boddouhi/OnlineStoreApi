namespace BusinessLogic.Services.Interfaces;

/// <summary>
/// Batch 92 (FP 38) — پردازش یک نوبت از صف خروجی اعلان‌ها زیر قفل <c>sp_getapplock</c>.
/// جدا از HostedService تا تست‌ها بدون انتظار تایمر بتوانند آن را صدا بزنند.
/// </summary>
public interface IOutboxDispatcher
{
    Task<int> DispatchBatchAsync(CancellationToken cancellationToken = default);
}