using Application.Entities;
using BusinessLogic.DTOs.Payment;
using BusinessLogic.DTOs.Shared;

namespace BusinessLogic.Services.Interfaces;

/// <summary>
/// Batch 85 — شروع پرداخت و کوئری‌های خواندنی پرداخت.
/// </summary>
public interface IPaymentInitiationService
{
    Task<InitiatePaymentResultDto> InitiateAsync(
        int orderId,
        string? idempotencyKey,
        CancellationToken cancellationToken = default,
        string? returnTarget = null);

    Task<PaymentDto?> GetByOrderAsync(int orderId, CancellationToken cancellationToken = default);

    Task<PagedResult<PaymentDto>> GetPaymentsAsync(
        PaymentState? state,
        PaymentGatewayType? gateway,
        int? orderId,
        DateTime? fromUtc,
        DateTime? toUtc,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);
}
