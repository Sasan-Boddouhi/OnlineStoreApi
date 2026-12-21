using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.OrderItem;

namespace BusinessLogic.Services.Interfaces;

/// <summary>
/// Batch 85 — عملیات ایجاد، افزودن قلم و گذارهای وضعیت سفارش (لغو، تحویل، مرجوعی).
/// </summary>
public interface IOrderLifecycleService
{
    Task<OrderDto> CreateEmptyOrderAsync(
        int customerId,
        string shippingFullName,
        string shippingAddress,
        string shippingPhone,
        string? idempotencyKey = null,
        string? shippingProvince = null,
        string? shippingCity = null,
        string? shippingPostalCode = null,
        string? customerNote = null,
        CancellationToken cancellationToken = default);

    Task<OrderDto> AddItemsToOrderAsync(
        int orderId,
        IEnumerable<AddOrderItemDto> itemsDto,
        CancellationToken cancellationToken = default);

    Task<OrderDto> CancelOrderAsync(int orderId, CancellationToken cancellationToken = default);

    Task<OrderDto> MarkShippedAsync(int orderId, ShipOrderRequest request, CancellationToken cancellationToken = default);

    Task<OrderDto> MarkDeliveredAsync(int orderId, CancellationToken cancellationToken = default);

    Task<OrderDto> MarkReturnedAsync(int orderId, CancellationToken cancellationToken = default);
}