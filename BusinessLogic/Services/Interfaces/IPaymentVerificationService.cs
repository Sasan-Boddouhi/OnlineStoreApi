using BusinessLogic.DTOs.Payment;
using BusinessLogic.DTOs.Shared;

namespace BusinessLogic.Services.Interfaces;

/// <summary>
/// Batch 85 — تأیید پرداخت نزد درگاه، تطبیق پرداخت‌های رهاشده و صف بررسی دستی.
/// </summary>
public interface IPaymentVerificationService
{
    Task<PaymentDto> VerifyAsync(string authority, CancellationToken cancellationToken = default);

    Task<PaymentReconciliationDto> VerifyByAuthorityAsync(
        string authority,
        CancellationToken cancellationToken = default);

    Task<PaymentReconciliationDto> ReconcileStalePaymentAsync(
        int paymentId,
        bool askGateway,
        int abandonedAfterMinutes,
        CancellationToken cancellationToken = default);

    Task<PaymentReconciliationDto> ReconcileBeforeOrderCancellationAsync(
        int paymentId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<PaymentReviewDto>> GetReviewQueueAsync(
        int pageNumber,
        int pageSize,
        bool includeResolved = false,
        CancellationToken cancellationToken = default);

    Task<PaymentReviewDto> ResolveReviewAsync(
        int paymentId,
        string note,
        CancellationToken cancellationToken = default);
}
