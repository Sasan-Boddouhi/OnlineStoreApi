namespace BusinessLogic.Services.Interfaces;

/// <summary>Phase 18 (Batch 118): قرارداد منبع نرخ ارز (ریال کامل) برای تزریق منابع زنده یا دستی.</summary>
public interface IExchangeRateProvider
{
    string ProviderName { get; }

    /// <summary>دریافت نرخ‌های بازار بر حسب ریال کامل به ازای یک واحد ارز (TRY, USD, EUR).</summary>
    Task<IReadOnlyDictionary<string, decimal>> FetchMarketRatesRialAsync(
        IReadOnlyCollection<string> currencyCodes,
        CancellationToken cancellationToken = default);
}