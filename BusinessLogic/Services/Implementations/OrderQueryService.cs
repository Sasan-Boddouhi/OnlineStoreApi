using Application.Common.Constants;
using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using AutoMapper;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.OrderItem;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Batch 85 — کوئری‌های خواندنی سفارش (فهرست سفارش‌های مشتری، جزئیات سفارش و گزارش سفارش‌های ادمین).
/// </summary>
public sealed class OrderQueryService : IOrderQueryService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMapper _mapper;
    private readonly ILogger<OrderQueryService> _logger;
    private readonly ICurrentUserService _currentUserService;
    private readonly TimeProvider _timeProvider;

    public OrderQueryService(
        IUnitOfWork unitOfWork,
        IMapper mapper,
        ILogger<OrderQueryService> logger,
        ICurrentUserService currentUserService,
        TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _mapper = mapper;
        _logger = logger;
        _currentUserService = currentUserService;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<PagedResult<OrderDto>> GetOrdersAsync(
        int userId,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Retrieving orders for user {UserId}", userId);
        (pageNumber, pageSize) = NormalizePage(pageNumber, pageSize);

        var customer = await _unitOfWork.Repository<Customer>()
            .FirstOrDefaultAsync(
                new Spec<Customer>().Where(c => c.UserId == userId),
                cancellationToken);

        if (customer == null)
            return new PagedResult<OrderDto> { PageNumber = pageNumber, PageSize = pageSize };

        var spec = new Spec<Order>()
            .Where(o => o.Customer.UserId == userId)
            .OrderByDescending(o => o.OrderDate);

        var repository = _unitOfWork.Repository<Order>();
        var total = await repository.CountAsync(spec, cancellationToken);
        var orders = await repository.ListAsync(spec.ApplyPaging((pageNumber - 1) * pageSize, pageSize), cancellationToken);

        return new PagedResult<OrderDto>
        {
            Items = _mapper.Map<List<OrderDto>>(orders),
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total
        };
    }

    public async Task<OrderDetailsDto?> GetOrderDetailsAsync(
        int userId,
        int orderId,
        CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("Retrieving order details for user {UserId}, order {OrderId}", userId, orderId);

        var isAdmin = await _currentUserService.HasPermissionAsync(PermissionCodes.OrdersRead, cancellationToken);

        Spec<Order> spec;
        if (isAdmin)
        {
            spec = new Spec<Order>()
                .Where(o => o.OrderId == orderId)
                .Include(o => o.OrderItems)
                .Include(o => o.Invoice)
                .Include(o => o.SellerGroups)
                .Include(o => o.Payments);
        }
        else
        {
            var customer = await _unitOfWork.Repository<Customer>()
                .FirstOrDefaultAsync(
                    new Spec<Customer>().Where(c => c.UserId == userId),
                    cancellationToken);

            if (customer == null)
                return null;

            spec = new Spec<Order>()
                .Where(o => o.OrderId == orderId && o.Customer.UserId == userId)
                .Include(o => o.OrderItems)
                .Include(o => o.Invoice)
                .Include(o => o.SellerGroups)
                .Include(o => o.Payments);
        }

        var order = await _unitOfWork.Repository<Order>().FirstOrDefaultAsync(spec, cancellationToken);
        if (order == null)
            return null;

        var sellerIds = order.SellerGroups.Select(g => g.SellerId).Distinct().ToList();
        var sellers = sellerIds.Count == 0
            ? new Dictionary<int, Seller>()
            : (await _unitOfWork.Repository<Seller>()
                .ListAsync(new Spec<Seller>().Where(s => sellerIds.Contains(s.SellerId)), cancellationToken))
                .ToDictionary(s => s.SellerId);

        var groups = order.SellerGroups
            .OrderBy(g => g.OrderSellerGroupId)
            .Select(g => new OrderGroupDto
            {
                OrderSellerGroupId = g.OrderSellerGroupId,
                SellerId = g.SellerId,
                SellerName = sellers.TryGetValue(g.SellerId, out var seller) ? seller.StoreName : string.Empty,
                Status = g.Status,
                CarrierName = g.CarrierName,
                TrackingNumber = g.TrackingNumber,
                ShippedAtUtc = g.ShippedAtUtc,
                DeliveredAtUtc = g.DeliveredAt,
                ShippingAmount = g.ShippingAmount,
                SubTotal = g.SubTotal,
                Items = order.OrderItems
                    .Where(i => i.OrderSellerGroupId == g.OrderSellerGroupId)
                    .OrderBy(i => i.OrderItemId)
                    .Select(MapOrderItem)
                    .ToList()
            })
            .ToList();

        var payment = order.Payments
            .OrderByDescending(p => p.State == PaymentState.Succeeded)
            .ThenByDescending(p => p.PaymentId)
            .Select(p => new OrderPaymentDto
            {
                PaymentId = p.PaymentId,
                State = p.State,
                PaidAtUtc = order.PaidAtUtc ?? p.LastStateChangedAtUtc,
                Reference = p.TransactionId
            })
            .FirstOrDefault();

        var latestDelivery = order.SellerGroups
            .Where(g => g.DeliveredAt.HasValue)
            .Select(g => g.DeliveredAt!.Value)
            .DefaultIfEmpty()
            .Max();

        DateTime? returnDeadline = latestDelivery != default
            && order.Status is not (OrderStatus.Cancelled or OrderStatus.Returned)
            ? latestDelivery.AddDays(7)
            : null;

        var canCancel = order.Status is OrderStatus.Pending or OrderStatus.Processing
            && !order.SellerGroups.Any(g => g.Status is SellerGroupStatus.Shipped
                or SellerGroupStatus.Delivered or SellerGroupStatus.Returned);

        return new OrderDetailsDto
        {
            OrderId = order.OrderId,
            OrderNumber = order.OrderNumber,
            OrderDate = order.OrderDate,
            TotalAmount = order.TotalAmount,
            Status = order.Status,
            ShippingFullName = order.ShippingFullName,
            ShippingAddress = order.ShippingAddress,
            ShippingPhoneNumber = order.ShippingPhoneNumber,
            ShippingProvince = order.ShippingProvince,
            ShippingCity = order.ShippingCity,
            ShippingPostalCode = order.ShippingPostalCode,
            CustomerNote = order.CustomerNote,
            PaidAtUtc = order.PaidAtUtc,
            CancelledAtUtc = order.CancelledAtUtc,
            ShippingCost = order.ShippingCost,
            DiscountAmount = order.DiscountAmount,
            WalletAmountUsed = order.WalletAmountUsed,
            GatewayPayableAmount = order.GatewayPayableAmount,
            PaymentMethod = order.PaymentMethod,
            BankTransferReceiptReference = order.BankTransferReceiptReference,
            BankTransferReceiptUrl = Profiles.OrderProfile.FormatReceiptUrl(order),
            BankTransferSubmittedAtUtc = order.BankTransferSubmittedAtUtc,
            Items = order.OrderItems.Select(MapOrderItem).ToList(),
            Groups = groups,
            Payment = payment,
            CanCancel = canCancel,
            CanRequestReturn = returnDeadline.HasValue && _timeProvider.GetUtcNow().UtcDateTime <= returnDeadline.Value,
            ReturnDeadlineUtc = returnDeadline,
            InvoiceNumber = order.Invoice?.InvoiceNumber,
            IsPaid = (order.PaidAtUtc.HasValue && ((order.WalletAmountUsed >= order.TotalAmount && order.TotalAmount > 0m) || order.PaymentMethod == OrderPaymentMethod.BankTransfer || order.PaymentMethod == OrderPaymentMethod.CashOnDelivery))
                     || (order.Invoice != null && order.Invoice.Status is InvoiceStatus.Paid or InvoiceStatus.Credited)
        };
    }

    public async Task<PagedResult<OrderDto>> GetAdminOrdersAsync(
        OrderStatus? status,
        int pageNumber = 1,
        int pageSize = 20,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        string? phoneNumber = null,
        string? orderNumber = null,
        CancellationToken cancellationToken = default)
    {
        (pageNumber, pageSize) = NormalizePage(pageNumber, pageSize);

        var from = fromUtc?.ToUniversalTime();
        var to = toUtc?.ToUniversalTime();
        if (from.HasValue && to.HasValue && from.Value > to.Value)
            throw new UnprocessableEntityException("بازهٔ تاریخ نامعتبر است؛ ابتدا باید پیش از پایان باشد.", "VALIDATION_ERROR");

        var spec = new Spec<Order>().OrderByDescending(o => o.OrderDate);
        if (status.HasValue)
            spec.Where(o => o.Status == status.Value);
        if (from.HasValue)
            spec.Where(o => o.OrderDate >= from.Value);
        if (to.HasValue)
            spec.Where(o => o.OrderDate <= to.Value);
        if (!string.IsNullOrWhiteSpace(phoneNumber))
        {
            var normalizedPhone = IranianPhoneNumber.NormalizeOrThrow(phoneNumber);
            spec.Where(o => o.ShippingPhoneNumber == normalizedPhone);
        }
        if (!string.IsNullOrWhiteSpace(orderNumber))
        {
            var number = orderNumber.Trim();
            spec.Where(o => o.OrderNumber == number);
        }

        var totalCount = await _unitOfWork.Repository<Order>().CountAsync(spec, cancellationToken);
        spec.ApplyPaging((pageNumber - 1) * pageSize, pageSize);
        var orders = await _unitOfWork.Repository<Order>().ListAsync(spec, cancellationToken);

        return new PagedResult<OrderDto>
        {
            Items = _mapper.Map<List<OrderDto>>(orders),
            TotalCount = totalCount,
            PageNumber = pageNumber,
            PageSize = pageSize
        };
    }

    private static (int PageNumber, int PageSize) NormalizePage(int pageNumber, int pageSize)
        => (Math.Max(1, pageNumber), Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, 100));

    private static OrderItemDto MapOrderItem(OrderItem i) => new()
    {
        OrderItemId = i.OrderItemId,
        ProductId = i.ProductId,
        VariantId = i.VariantId,
        ListingId = i.ListingId,
        ProductName = i.ProductName,
        VariantName = i.VariantName,
        ProductImageUrl = i.ProductImageUrl,
        SellerStoreName = i.SellerStoreName,
        Quantity = i.Quantity,
        ReturnedQuantity = i.ReturnedQuantity,
        UnitPrice = i.UnitPrice,
        TotalPrice = i.TotalPrice
    };
}