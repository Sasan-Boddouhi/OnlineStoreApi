using BusinessLogic.Services.Interfaces;

namespace Online_Store_Application.Services;

/// <summary>
/// M7.7 / F-42 / ARC-09 — زمان‌بندِ پاک‌سازی روزانهٔ توکن‌های تازه‌سازی منقضی/لغوشده، نشست‌های کهنه و کدهای OTP.
/// منطق در <see cref="ITokenSessionCleaner"/> است.
/// </summary>
public sealed class ExpiredTokenCleanupService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ExpiredTokenCleanupService> _logger;
    private readonly TimeSpan _interval = TimeSpan.FromHours(24);

    public ExpiredTokenCleanupService(
        IServiceScopeFactory scopeFactory,
        ILogger<ExpiredTokenCleanupService> logger,
        TimeProvider? timeProvider = null)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("ExpiredTokenCleanupService started with interval {Interval}.", _interval);

        using var timer = new PeriodicTimer(_interval, _timeProvider);

        do
        {
            await RunCleanupAsync(stoppingToken);
            await RunOtpCleanupAsync(stoppingToken);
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

    public async Task<int> RunOtpCleanupAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var cleaner = scope.ServiceProvider.GetRequiredService<ITokenSessionCleaner>();
            return await cleaner.PurgeExpiredOtpCodesAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred while purging old OTP codes.");
            return 0;
        }
    }

    public async Task<int> RunCleanupAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var cleaner = scope.ServiceProvider.GetRequiredService<ITokenSessionCleaner>();
            var tokens = await cleaner.PurgeExpiredTokensAsync(cancellationToken);
            var sessions = await cleaner.PurgeExpiredSessionsAsync(cancellationToken);
            return tokens + sessions;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred during ExpiredTokenCleanupService execution.");
            return 0;
        }
    }
}
