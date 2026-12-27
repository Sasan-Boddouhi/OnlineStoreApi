using Application.Entities;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.OrderItem;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Batch 85 — نمای نازک بر روی <see cref="IOrderQueryService"/> و <see cref="IOrderLifecycleService"/>.
/// منطق واقعی در دو سرویس تخصصی است.
/// </summary>
public sealed class OrderService : IOrderService
{
    private readonly IOrderQueryService _queryService;
    private readonly IOrderLifecycleService _lifecycleService;

    public OrderService(IOrderQueryService queryService, IOrderLifecycleService lifecycleService)
    {
        _queryService = queryService;
        _lifecycleService = lifecycleService;
    }

    public Task<OrderDto> CreateEmptyOrderAsync(
        int customerId,
        string shippingFullName,
        string shippingAddress,
        string shippingPhone,
        string? idempotencyKey = null,
        string? shippingProvince = null,
        string? shippingCity = null,
        string? shippingPostalCode = null,
        string? customerNote = null,
        CancellationToken cancellationToken = default)
        => _lifecycleService.CreateEmptyOrderAsync(
            customerId, shippingFullName, shippingAddress, shippingPhone,
            idempotencyKey, shippingProvince, shippingCity, shippingPostalCode,
            customerNote, cancellationToken);

    public Task<OrderDto> AddItemsToOrderAsync(
        int orderId,
        IEnumerable<AddOrderItemDto> itemsDto,
        CancellationToken cancellationToken = default)
        => _lifecycleService.AddItemsToOrderAsync(orderId, itemsDto, cancellationToken);

    public Task<PagedResult<OrderDto>> GetOrdersAsync(
        int userId,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
        => _queryService.GetOrdersAsync(userId, pageNumber, pageSize, cancellationToken);

    public Task<OrderDetailsDto?> GetOrderDetailsAsync(
        int userId,
        int orderId,
        CancellationToken cancellationToken = default)
        => _queryService.GetOrderDetailsAsync(userId, orderId, cancellationToken);

    public Task<PagedResult<OrderDto>> GetAdminOrdersAsync(
        OrderStatus? status,
        int pageNumber = 1,
        int pageSize = 20,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        string? phoneNumber = null,
        string? orderNumber = null,
        CancellationToken cancellationToken = default)
        => _queryService.GetAdminOrdersAsync(
            status, pageNumber, pageSize, fromUtc, toUtc, phoneNumber, orderNumber, cancellationToken);

    public Task<OrderDto> CancelOrderAsync(int orderId, CancellationToken cancellationToken = default)
        => _lifecycleService.CancelOrderAsync(orderId, cancellationToken);

    public Task<OrderDto> MarkShippedAsync(int orderId, ShipOrderRequest request, CancellationToken cancellationToken = default)
        => _lifecycleService.MarkShippedAsync(orderId, request, cancellationToken);

    public Task<OrderDto> MarkDeliveredAsync(int orderId, CancellationToken cancellationToken = default)
        => _lifecycleService.MarkDeliveredAsync(orderId, cancellationToken);

    public Task<OrderDto> MarkReturnedAsync(int orderId, CancellationToken cancellationToken = default)
        => _lifecycleService.MarkReturnedAsync(orderId, cancellationToken);
}