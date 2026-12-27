using Application.Entities;
using BusinessLogic.DTOs.ProxyOrder;
using BusinessLogic.DTOs.Shared;

namespace BusinessLogic.Services.Interfaces;

/// <summary>Phase 18 (Batch 118): ماژول خرید از خارج با لینک محصول (سفارش نیابتی ترکیه و بین‌المللی).</summary>
public interface IProxyOrderService
{
    Task<ProxyOrderPublicConfigDto> GetPublicConfigAsync(CancellationToken cancellationToken = default);
    Task<ProxyOrderSettingsDto> GetAdminSettingsAsync(CancellationToken cancellationToken = default);
    Task<ProxyOrderSettingsDto> UpdateAdminSettingsAsync(ProxyOrderSettingsDto dto, CancellationToken cancellationToken = default);
    Task<InspectProxyUrlResultDto> InspectUrlAsync(string url, CancellationToken cancellationToken = default);
    Task<ProxyQuoteDto> QuoteAsync(ProxyQuoteRequest request, CancellationToken cancellationToken = default);
    Task<ProxyOrderDto> CreateAsync(CreateProxyOrderDto dto, CancellationToken cancellationToken = default);
    Task<PagedResult<ProxyOrderDto>> GetMyOrdersAsync(int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default);
    Task<ProxyOrderDto> GetByIdAsync(int proxyOrderId, CancellationToken cancellationToken = default);
    Task<ProxyOrderDto> SubmitReceiptAsync(int proxyOrderId, SubmitProxyReceiptDto dto, CancellationToken cancellationToken = default);
    Task<ProxyOrderDto> UploadReceiptAsync(
        int proxyOrderId,
        string? reference,
        Stream content,
        string fileName,
        string contentType,
        long fileLength,
        CancellationToken cancellationToken = default);
    Task<(Stream Stream, string ContentType, string FileName)> GetReceiptFileAsync(int proxyOrderId, CancellationToken cancellationToken = default);
    Task<ProxyOrderDto> CancelAsync(int proxyOrderId, string? reason, CancellationToken cancellationToken = default);

    // Admin operations
    Task<PagedResult<ProxyOrderDto>> GetAdminOrdersAsync(
        ProxyOrderStatus? status = null,
        string? search = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);
    Task<ProxyOrderDto> ConfirmPaymentAsync(int proxyOrderId, ConfirmProxyPaymentDto dto, CancellationToken cancellationToken = default);
    Task<ProxyOrderDto> RejectReceiptAsync(int proxyOrderId, RejectProxyReceiptDto dto, CancellationToken cancellationToken = default);
    Task<ProxyOrderDto> AdjustQuoteAsync(int proxyOrderId, AdjustProxyQuoteDto dto, CancellationToken cancellationToken = default);
    Task<ProxyOrderDto> UpdateStatusAsync(int proxyOrderId, UpdateProxyOrderStatusDto dto, CancellationToken cancellationToken = default);
    Task<ProxyOrderDto> RefundAsync(int proxyOrderId, RefundProxyOrderDto dto, CancellationToken cancellationToken = default);
}