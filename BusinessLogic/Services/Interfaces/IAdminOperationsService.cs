using Application.Entities;
using BusinessLogic.DTOs.Operations;
using BusinessLogic.DTOs.Shared;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BusinessLogic.Services.Interfaces;

/// <summary>Phase 17 (Batch 104): عملیات گروهی کاتالوگ، خروجی CSV، مانیتور صف Outbox و خوراک Sitemap سئو.</summary>
public interface IAdminOperationsService
{
    Task<BulkPriceUpdateResult> BulkUpdatePricesAsync(BulkPriceUpdateRequest request, CancellationToken cancellationToken = default);
    Task<BulkStockUpdateResult> BulkUpdateStockAsync(BulkStockUpdateRequest request, CancellationToken cancellationToken = default);
    Task<byte[]> ExportOrdersCsvAsync(DateTime? fromUtc, DateTime? toUtc, OrderStatus? status, CancellationToken cancellationToken = default);
    Task<byte[]> ExportProductsCsvAsync(int? categoryId, bool includeInactive, CancellationToken cancellationToken = default);
    Task<PagedResult<OutboxMessageAdminDto>> GetOutboxMessagesAsync(OutboxMessageStatus? status, string? eventType, int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default);
    Task<OutboxMessageAdminDto> RetryOutboxMessageAsync(long outboxMessageId, CancellationToken cancellationToken = default);
    Task<SitemapFeedDto> GetSitemapFeedAsync(CancellationToken cancellationToken = default);
}