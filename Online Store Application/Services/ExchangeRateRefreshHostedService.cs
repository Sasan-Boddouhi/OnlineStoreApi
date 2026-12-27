using Application.Options;
using BusinessLogic.Services.Interfaces;
using Microsoft.Extensions.Options;

namespace Online_Store_Application.Services;

/// <summary>
/// Phase 18 (Batch 118) — سرویس پس‌زمینهٔ به‌روزرسانی خودکار نرخ ارز (پیش‌فرض هر ۵ دقیقه).
/// در محیط Testing یا وقتی Provider برابر Manual است بدون خطا غیرفعال می‌ماند.
/// </summary>
public sealed class ExchangeRateRefreshHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptionsMonitor<ExchangeRateOptions> _options;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<ExchangeRateRefreshHostedService> _logger;

    public ExchangeRateRefreshHostedService(
        IServiceScopeFactory scopeFactory,
        IOptionsMonitor<ExchangeRateOptions> options,
        IHostEnvironment environment,
        ILogger<ExchangeRateRefreshHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _environment = environment;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_environment.IsEnvironment("Testing"))
            return;

        // کمی تأخیر تا بالاآمدن کامل برنامه و مایگریشن‌ها
        try { await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            var opts = _options.CurrentValue;
            if (opts.AutoRefreshEnabled && !string.Equals(opts.Provider, "Manual", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var service = scope.ServiceProvider.GetRequiredService<IExchangeRateService>();
                    var result = await service.RefreshFromProviderAsync(stoppingToken);
                    _logger.LogInformation(
                        "Exchange rate refresh ({Provider}): updated={Updated}, skipped={Skipped}, warning={Warning}",
                        result.Provider, result.UpdatedCount, result.SkippedCount, result.Warning ?? "none");
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Unhandled error in ExchangeRateRefreshHostedService; retrying on next tick.");
                }
            }

            var intervalMinutes = Math.Clamp(opts.RefreshIntervalMinutes, 1, 1440);
            try { await Task.Delay(TimeSpan.FromMinutes(intervalMinutes), stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}