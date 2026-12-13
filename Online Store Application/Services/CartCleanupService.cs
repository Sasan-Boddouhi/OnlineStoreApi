using BusinessLogic.Services.Interfaces;

namespace Online_Store_Application.Services;

/// <summary>
/// M7.7 / ARC-09 — زمان‌بندِ اجرای دوره‌ای پاک‌سازی سبدهای خرید رهاشدهٔ مهمان.
/// منطق در <see cref="IGuestCartCleaner"/> است.
/// </summary>
public sealed class CartCleanupService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<CartCleanupService> _logger;
    private readonly TimeSpan _interval = TimeSpan.FromHours(1);

    public CartCleanupService(
        IServiceScopeFactory scopeFactory,
        ILogger<CartCleanupService> logger,
        TimeProvider? timeProvider = null)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("CartCleanupService started with interval {Interval}.", _interval);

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
            var cleaner = scope.ServiceProvider.GetRequiredService<IGuestCartCleaner>();
            return await cleaner.CleanAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred during CartCleanupService execution.");
            return 0;
        }
    }
}
