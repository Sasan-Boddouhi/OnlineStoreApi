using Application.Common.Constants;
using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using AutoMapper;
using BusinessLogic.DTOs.Invoice;
using BusinessLogic.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace BusinessLogic.Services.Implementations
{
    public sealed class InvoiceService : IInvoiceService
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly ICurrentUserService _currentUser;
        private readonly ILogger<InvoiceService> _logger;
        private readonly IReceiptNumberGenerator? _receiptNumberGenerator;
        private readonly TimeProvider _timeProvider;

        public InvoiceService(
            IUnitOfWork unitOfWork,
            IMapper mapper,
            ICurrentUserService currentUser,
            ILogger<InvoiceService> logger,
            IReceiptNumberGenerator? receiptNumberGenerator = null,
            TimeProvider? timeProvider = null)
        {
            _unitOfWork = unitOfWork;
            _ = mapper;
            _currentUser = currentUser;
            _logger = logger;
            _receiptNumberGenerator = receiptNumberGenerator;
            _timeProvider = timeProvider ?? TimeProvider.System;
        }

        public async Task<OrderReceiptDto> CreateInvoiceAsync(int orderId, decimal taxAmount = 0, decimal discountAmount = 0, CancellationToken cancellationToken = default)
        {
            var order = await _unitOfWork.Repository<Order>()
                .FirstOrDefaultAsync(
                    new Spec<Order>().Where(o => o.OrderId == orderId)
                        .Include(o => o.OrderItems)
                        .Include(o => o.SellerGroups)
                        .Include(o => o.Payments)
                        .Include(o => o.Invoice),
                    cancellationToken)
                ?? await _unitOfWork.Repository<Order>().GetByIdAsync(orderId, cancellationToken);

            if (order == null) throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");

            if (order.Status != OrderStatus.Processing)
                throw new ConflictException("سفارش باید تایید شده باشد.", "ORDER_NOT_PROCESSING");

            if (order.Invoice != null) throw new ConflictException("فاکتور قبلاً ایجاد شده است.", "INVOICE_ALREADY_EXISTS");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            long seq;
            if (_receiptNumberGenerator is not null)
                (seq, _) = await _receiptNumberGenerator.NextAsync(cancellationToken);
            else
                seq = order.OrderId;

            var invoice = Invoice.CreateReceipt(order, seq, now);
            if (discountAmount > 0m && invoice.DiscountAmount == 0m)
            {
                invoice.DiscountAmount = discountAmount;
                invoice.TotalAmount = Math.Max(0m, invoice.SubTotalAmount - discountAmount + invoice.ShippingAmount);
            }

            await _unitOfWork.Repository<Invoice>().AddAsync(invoice, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            _logger.LogInformation("Receipt {ReceiptNumber} created for order {OrderId}", invoice.InvoiceNumber, orderId);
            return await BuildReceiptDtoAsync(invoice, order, cancellationToken);
        }

        public async Task<OrderReceiptDto?> GetByIdAsync(int invoiceId, CancellationToken cancellationToken = default)
        {
            var invoice = await _unitOfWork.Repository<Invoice>()
                .FirstOrDefaultAsync(new Spec<Invoice>().Where(i => i.InvoiceId == invoiceId).Include(i => i.Order), cancellationToken);
            if (invoice?.Order == null) return null;
            await EnsureCanAccessAsync(invoice, cancellationToken);
            return await LoadAndBuildReceiptDtoAsync(invoice, cancellationToken);
        }

        public async Task<OrderReceiptDto?> GetByOrderAsync(int orderId, CancellationToken cancellationToken = default)
        {
            var invoice = await _unitOfWork.Repository<Invoice>()
                .FirstOrDefaultAsync(new Spec<Invoice>().Where(i => i.OrderId == orderId).Include(i => i.Order), cancellationToken);
            if (invoice?.Order == null) return null;
            await EnsureCanAccessAsync(invoice, cancellationToken);
            return await LoadAndBuildReceiptDtoAsync(invoice, cancellationToken);
        }

        public async Task<OrderReceiptDto?> GetOrderReceiptAsync(int orderId, CancellationToken cancellationToken = default)
        {
            var userId = _currentUser.TryGetCurrentUserId();
            if (userId is null)
                return null;

            var canReadAll = await _currentUser.HasPermissionAsync(PermissionCodes.OrdersRead, cancellationToken)
                || await _currentUser.HasPermissionAsync(PermissionCodes.FinanceRead, cancellationToken);

            var invoice = await _unitOfWork.Repository<Invoice>()
                .FirstOrDefaultAsync(
                    new Spec<Invoice>().Where(i => i.OrderId == orderId).Include(i => i.Order),
                    cancellationToken);
            if (invoice?.Order == null)
                return null;

            if (!canReadAll)
            {
                var customer = await _unitOfWork.Repository<Customer>().GetByIdAsync(invoice.Order.CustomerId, cancellationToken);
                if (customer is null || customer.UserId != userId.Value)
                    return null;
            }

            return await LoadAndBuildReceiptDtoAsync(invoice, cancellationToken);
        }

        public async Task<IEnumerable<OrderReceiptDto>> GetMyInvoicesAsync(CancellationToken cancellationToken = default)
        {
            var userId = _currentUser.TryGetCurrentUserId();
            if (userId is null) return Enumerable.Empty<OrderReceiptDto>();

            var customer = await _unitOfWork.Repository<Customer>()
                .FirstOrDefaultAsync(new Spec<Customer>().Where(c => c.UserId == userId.Value), cancellationToken);
            if (customer is null) return Enumerable.Empty<OrderReceiptDto>();

            var invoices = await _unitOfWork.Repository<Invoice>()
                .ListAsync(new Spec<Invoice>().Where(i => i.Order.CustomerId == customer.CustomerId).Include(i => i.Order).OrderByDescending(i => i.InvoiceId), cancellationToken);

            var result = new List<OrderReceiptDto>(invoices.Count);
            foreach (var invoice in invoices)
                result.Add(await LoadAndBuildReceiptDtoAsync(invoice, cancellationToken));
            return result;
        }

        public async Task<OrderReceiptDto> MarkAsPaidAsync(int invoiceId, CancellationToken cancellationToken = default)
        {
            var invoice = await _unitOfWork.Repository<Invoice>()
                .FirstOrDefaultAsync(new Spec<Invoice>().Where(i => i.InvoiceId == invoiceId).Include(i => i.Order).AsTracking(), cancellationToken);

            if (invoice is null)
                throw new NotFoundException("فاکتور یافت نشد.", "INVOICE_NOT_FOUND");

            invoice.MarkAsPaid(_timeProvider.GetUtcNow().UtcDateTime);
            _unitOfWork.Repository<Invoice>().Update(invoice);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            _logger.LogInformation("Receipt {InvoiceId} marked as paid", invoiceId);
            return await LoadAndBuildReceiptDtoAsync(invoice, cancellationToken);
        }

        private async Task EnsureCanAccessAsync(Invoice invoice, CancellationToken cancellationToken)
        {
            // Batch 57 (F-21): دسترسی مالی با مجوز finance.read، نه نام نقش.
            if (await _currentUser.HasPermissionAsync(PermissionCodes.FinanceRead, cancellationToken))
                return;

            var userId = _currentUser.TryGetCurrentUserId();
            if (userId is null)
                throw new ForbiddenException("دسترسی به رسید مجاز نیست.", "INVOICE_FORBIDDEN");
            var customer = await _unitOfWork.Repository<Customer>().GetByIdAsync(invoice.Order.CustomerId, cancellationToken);
            if (customer is null || customer.UserId != userId.Value)
                throw new ForbiddenException("دسترسی به رسید مجاز نیست.", "INVOICE_FORBIDDEN");
        }

        private async Task<OrderReceiptDto> LoadAndBuildReceiptDtoAsync(Invoice invoice, CancellationToken cancellationToken)
        {
            var order = await _unitOfWork.Repository<Order>()
                .FirstOrDefaultAsync(
                    new Spec<Order>()
                        .Where(o => o.OrderId == invoice.OrderId)
                        .Include(o => o.OrderItems)
                        .Include(o => o.SellerGroups)
                        .Include(o => o.Payments),
                    cancellationToken)
                ?? invoice.Order;

            return await BuildReceiptDtoAsync(invoice, order, cancellationToken);
        }

        private async Task<OrderReceiptDto> BuildReceiptDtoAsync(Invoice invoice, Order? order, CancellationToken cancellationToken)
        {
            var sellerIds = order?.SellerGroups.Select(g => g.SellerId).Distinct().ToList() ?? new List<int>();
            Dictionary<int, Seller> sellers;
            if (sellerIds.Count == 0)
            {
                sellers = new Dictionary<int, Seller>();
            }
            else
            {
                var sellerRepo = _unitOfWork.Repository<Seller>();
                sellers = sellerRepo is null
                    ? new Dictionary<int, Seller>()
                    : (await sellerRepo.ListAsync(new Spec<Seller>().Where(s => sellerIds.Contains(s.SellerId)), cancellationToken))
                        .ToDictionary(s => s.SellerId);
            }

            var paymentRef = order?.Payments?
                .Where(p => p.State is PaymentState.Succeeded or PaymentState.RefundPending or PaymentState.Refunded)
                .OrderByDescending(p => p.PaymentId)
                .Select(p => !string.IsNullOrWhiteSpace(p.GatewayReference) ? p.GatewayReference : p.TransactionId)
                .FirstOrDefault(r => !string.IsNullOrWhiteSpace(r));

            if (string.IsNullOrWhiteSpace(paymentRef) && order is not null)
            {
                if (order.PaymentMethod == OrderPaymentMethod.BankTransfer && !string.IsNullOrWhiteSpace(order.BankTransferReceiptReference))
                    paymentRef = order.BankTransferReceiptReference;
                else if (order.PaidAtUtc.HasValue && order.WalletAmountUsed >= order.TotalAmount && order.TotalAmount > 0m)
                    paymentRef = "WALLET";
                else if (order.PaidAtUtc.HasValue && order.PaymentMethod == OrderPaymentMethod.CashOnDelivery)
                    paymentRef = "COD";
            }

            var paidAmount = invoice.Status is InvoiceStatus.Paid or InvoiceStatus.Credited
                ? invoice.TotalAmount
                : 0m;

            var groups = new List<OrderReceiptGroupDto>();
            if (order is not null)
            {
                var itemsByGroup = order.OrderItems
                    .Where(i => i.OrderSellerGroupId.HasValue)
                    .GroupBy(i => i.OrderSellerGroupId!.Value)
                    .ToDictionary(g => g.Key, g => g.OrderBy(i => i.OrderItemId).ToList());

                foreach (var group in order.SellerGroups.OrderBy(g => g.OrderSellerGroupId))
                {
                    sellers.TryGetValue(group.SellerId, out var seller);
                    var items = itemsByGroup.TryGetValue(group.OrderSellerGroupId, out var list)
                        ? list
                        : new List<OrderItem>();

                    groups.Add(new OrderReceiptGroupDto
                    {
                        OrderSellerGroupId = group.OrderSellerGroupId,
                        SellerId = group.SellerId,
                        SellerStoreName = seller?.StoreName ?? items.FirstOrDefault()?.SellerStoreName ?? string.Empty,
                        SubTotal = group.SubTotal,
                        DiscountAmount = group.DiscountAmount,
                        ShippingAmount = group.ShippingAmount,
                        VatRate = 0m,
                        VatAmount = 0m,
                        TotalAmount = Math.Max(0m, group.SubTotal - group.DiscountAmount + group.ShippingAmount),
                        Items = items.Select(i => new OrderReceiptItemDto
                        {
                            OrderItemId = i.OrderItemId,
                            ProductId = i.ProductId,
                            VariantId = i.VariantId,
                            ProductName = i.ProductName ?? string.Empty,
                            VariantName = i.VariantName,
                            Quantity = i.Quantity,
                            ReturnedQuantity = i.ReturnedQuantity,
                            UnitPrice = i.UnitPrice,
                            TotalPrice = i.TotalPrice
                        }).ToList()
                    });
                }
            }

            return new OrderReceiptDto
            {
                ReceiptId = invoice.InvoiceId,
                InvoiceId = invoice.InvoiceId,
                OrderId = invoice.OrderId,
                OrderNumber = order?.OrderNumber ?? string.Empty,
                ReceiptNumber = invoice.InvoiceNumber,
                IsOfficialInvoice = invoice.IsOfficialInvoice,
                IssuedAtUtc = invoice.InvoiceDate,
                SubTotalAmount = invoice.SubTotalAmount,
                DiscountAmount = invoice.DiscountAmount,
                ShippingAmount = invoice.ShippingAmount,
                VatRate = invoice.VatRate,
                VatAmount = invoice.VatAmount,
                TotalAmount = invoice.TotalAmount,
                PaidAmount = paidAmount,
                CreditedAmount = invoice.CreditedAmount,
                PaymentMethod = order?.PaymentMethod ?? OrderPaymentMethod.OnlineGateway,
                WalletAmountUsed = order?.WalletAmountUsed ?? 0m,
                GatewayPayableAmount = order?.GatewayPayableAmount ?? invoice.TotalAmount,
                Status = invoice.Status,
                PaidAtUtc = invoice.PaidDate,
                CancelledAtUtc = invoice.CancelledAtUtc,
                CreditedAtUtc = invoice.CreditedAtUtc,
                CancellationOrCreditReason = invoice.CancellationOrCreditReason,
                PaymentReference = paymentRef,
                Groups = groups
            };
        }
    }
}