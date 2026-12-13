using BusinessLogic.DTOs.Payment;
using BusinessLogic.DTOs.Shared;

namespace BusinessLogic.Services.Interfaces;

/// <summary>
/// Batch 85 — درخواست برگشت وجه، تأیید واریز بانکی و صف برگشت وجه.
/// </summary>
public interface IRefundService
{
    Task<PaymentDto> RefundPaymentAsync(
        int paymentId,
        string? reason = null,
        CancellationToken cancellationToken = default);

    Task<PaymentDto> ConfirmRefundAsync(
        int paymentId,
        ConfirmRefundRequest request,
        CancellationToken cancellationToken = default);

    Task<PagedResult<PaymentDto>> GetRefundQueueAsync(
        int pageNumber,
        int pageSize,
        bool includeRefunded = false,
        CancellationToken cancellationToken = default);
}
