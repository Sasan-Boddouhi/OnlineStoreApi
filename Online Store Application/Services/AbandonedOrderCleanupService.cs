using BusinessLogic.Services.Implementations;
using BusinessLogic.Services.Interfaces;

namespace Online_Store_Application.Services;

/// <summary>
/// M7.9 / ARC-09 — زمان‌بندِ اجرای دوره‌ای پاک‌سازی سفارش‌های در انتظار رهاشده.
/// منطق دامنه و جداسازی scope per-order در <see cref="IAbandonedOrderSweeper"/> است.
/// </summary>
public sealed class AbandonedOrderCleanupService : BackgroundService
{
    /// <summary>سفارش Pending پس از این مدت (از OrderDate) رهاشده تلقی و لغو می‌شود.</summary>
    public static readonly TimeSpan OrderTimeout = AbandonedOrderSweeper.OrderTimeout;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AbandonedOrderCleanupService> _logger;
    private readonly TimeSpan _interval = TimeSpan.FromMinutes(10);

    public AbandonedOrderCleanupService(
        IServiceScopeFactory scopeFactory,
        ILogger<AbandonedOrderCleanupService> logger,
        TimeProvider? timeProvider = null)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("AbandonedOrderCleanupService started with interval {Interval}.", _interval);

        using var timer = new PeriodicTimer(_interval, _timeProvider);

        do
        {
            await RunCleanupAsync(stoppingToken);
        }
        while (await WaitForNextTickAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitForNextTickAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try
        {
            return await timer.WaitForNextTickAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    public async Task<int> RunCleanupAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var sweeper = scope.ServiceProvider.GetRequiredService<IAbandonedOrderSweeper>();
            return await sweeper.SweepAsync(_timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AbandonedOrderCleanupService iteration failed.");
            return 0;
        }
    }
}
