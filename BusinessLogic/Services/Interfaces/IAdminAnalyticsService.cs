using BusinessLogic.DTOs.Analytics;
using BusinessLogic.DTOs.Shared;

namespace BusinessLogic.Services.Interfaces;

/// <summary>Phase 17 (Batch 100) — گزارش‌های تحلیلی، نمودار فروش، پرفروش‌ترین کالاها و هشدار کمبود موجودی برای ادمین.</summary>
public interface IAdminAnalyticsService
{
    Task<AdminAnalyticsOverviewDto> GetOverviewAsync(
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DailySalesPointDto>> GetSalesSeriesAsync(
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AdminTopProductDto>> GetTopProductsAsync(
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        int top = 10,
        CancellationToken cancellationToken = default);

    Task<PagedResult<LowStockItemDto>> GetLowStockAsync(
        decimal? threshold = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);
}