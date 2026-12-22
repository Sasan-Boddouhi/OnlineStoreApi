using BusinessLogic.DTOs.ExchangeRate;

namespace BusinessLogic.Services.Interfaces;

/// <summary>Phase 18 (Batch 118): مدیریت و به‌روزرسانی خودکار نرخ‌های ارز.</summary>
public interface IExchangeRateService
{
    Task<IReadOnlyList<PublicExchangeRateDto>> GetPublicRatesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ExchangeRateDto>> GetAllAdminAsync(CancellationToken cancellationToken = default);
    Task<ExchangeRateDto> GetEffectiveRateAsync(string currencyCode, CancellationToken cancellationToken = default);
    Task<ExchangeRateDto> UpdateAsync(string currencyCode, UpdateExchangeRateDto dto, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ExchangeRateHistoryDto>> GetHistoryAsync(string currencyCode, int limit = 100, CancellationToken cancellationToken = default);
    Task<ExchangeRateRefreshResultDto> RefreshFromProviderAsync(CancellationToken cancellationToken = default);
}