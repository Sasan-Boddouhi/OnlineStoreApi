using Application.Entities;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.Shared;

namespace BusinessLogic.Services.Interfaces;

/// <summary>
/// Batch 85 — کوئری‌های خواندنی سفارش (مشتری و ادمین)، جداشده از <see cref="IOrderLifecycleService"/>.
/// </summary>
public interface IOrderQueryService
{
    Task<PagedResult<OrderDto>> GetOrdersAsync(
        int userId,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);

    Task<OrderDetailsDto?> GetOrderDetailsAsync(
        int userId,
        int orderId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<OrderDto>> GetAdminOrdersAsync(
        OrderStatus? status,
        int pageNumber = 1,
        int pageSize = 20,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        string? phoneNumber = null,
        string? orderNumber = null,
        CancellationToken cancellationToken = default);
}
