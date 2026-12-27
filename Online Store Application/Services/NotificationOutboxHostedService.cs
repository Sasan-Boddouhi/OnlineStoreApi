using Application.Options;
using BusinessLogic.Services.Interfaces;
using Microsoft.Extensions.Options;

namespace Online_Store_Application.Services;

/// <summary>
/// Batch 92 (FP 38) — سرویس میزبان دوره‌ای برای ارسال پیام‌های <c>OutboxMessage</c>.
/// منطق در <see cref="IOutboxDispatcher"/> است و این کلاس فقط زمان‌بندی و جداسازی خطا را انجام می‌دهد.
/// </summary>
public sealed class NotificationOutboxHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly OutboxOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<NotificationOutboxHostedService> _logger;

    public NotificationOutboxHostedService(
        IServiceScopeFactory scopeFactory,
        IOptions<OutboxOptions> options,
        TimeProvider timeProvider,
        ILogger<NotificationOutboxHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("Notification outbox dispatcher is disabled by configuration.");
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Max(1, _options.PollIntervalSeconds));
        _logger.LogInformation("Notification outbox dispatcher started: interval={Interval}, batchSize={BatchSize}.", interval, _options.BatchSize);

        using var timer = new PeriodicTimer(interval, _timeProvider);

        do
        {
            await RunOnceAsync(stoppingToken);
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

    private async Task RunOnceAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var dispatcher = scope.ServiceProvider.GetRequiredService<IOutboxDispatcher>();
            var sent = await dispatcher.DispatchBatchAsync(stoppingToken);
            if (sent > 0)
                _logger.LogInformation("Notification outbox dispatched {Count} SMS notification(s).", sent);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Notification outbox dispatch cycle failed; will retry on next tick.");
        }
    }
}