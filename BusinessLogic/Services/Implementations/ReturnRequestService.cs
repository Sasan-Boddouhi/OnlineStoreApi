using Application.Common.Constants;
using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using BusinessLogic.DTOs.Return;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Batch 64 — درخواست مرجوعی بسته‌به‌بسته.
///
/// <para>
/// قواعد:
/// </para>
/// <list type="bullet">
/// <item>فقط بستهٔ <b>تحویل‌شده</b> و حداکثر ۷ روز پس از تحویل قابل مرجوع است (همان پنجرهٔ تسویه).</item>
/// <item>مقدار مرجوعی هر قلم از باقی‌ماندهٔ قابل مرجوع کم می‌شود؛ درخواست‌های Requested/Approved هم رزرو
/// حساب می‌شوند تا دو درخواست هم‌زمان بیش از مقدار خریداری‌شده مرجوع نکنند.</item>
/// <item>مبالغ هنگام ثبت درخواست snapshot می‌شوند: سهم مشتری (پس از تخفیف) و سهم فروشنده (پس از تخفیف
/// فروشنده و کمیسیون). ارسال فقط وقتی برمی‌گردد که کل بسته مرجوع شود.</item>
/// <item>بازگشت به موجودی فقط وقتی انجام می‌شود که بررسی‌کننده آن را مجاز بداند <b>و</b> Listing هنوز
/// قابل‌فروش باشد (فروشندهٔ تأییدشده، محصول و واریانت فعال). کالای غیرقابل‌فروش به موجودی برنمی‌گردد.</item>
/// <item>تأیید، برای سهم فروشنده یک <see cref="SellerDebt"/> می‌سازد تا از تسویه‌های بعدی کسر شود؛ مبلغ برگشت
/// مشتری روی همین درخواست ثبت و فقط با شمارهٔ پیگیری بانکی تأیید می‌شود. برگشت وجه کامل سفارش همچنان از مسیر
/// <c>POST orders/{id}/return</c> و صف برگشت وجه پرداخت انجام می‌شود.</item>
/// </list>
/// </summary>
public sealed class ReturnRequestService : IReturnRequestService
{
    private const int MaxPageSize = 100;
    private const int ReturnWindowDays = 7;

    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUser;
    private readonly IInventoryService _inventoryService;
    private readonly IAuditService _auditService;
    private readonly ILedgerService _ledgerService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ReturnRequestService> _logger;
    private readonly INotificationOutboxService? _outbox;
    private readonly IWalletService? _walletService;

    public ReturnRequestService(
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUser,
        IInventoryService inventoryService,
        IAuditService auditService,
        ILedgerService ledgerService,
        TimeProvider timeProvider,
        ILogger<ReturnRequestService> logger,
        INotificationOutboxService? outbox = null,
        IWalletService? walletService = null)
    {
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _inventoryService = inventoryService;
        _auditService = auditService;
        _ledgerService = ledgerService;
        _timeProvider = timeProvider;
        _logger = logger;
        _outbox = outbox;
        _walletService = walletService;
    }

    // ==================== مشتری: ثبت ====================

    public async Task<ReturnRequestDto> CreateAsync(
        int orderId,
        CreateReturnRequestDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var userId = RequireUserId();
        var customer = await _unitOfWork.Repository<Customer>()
            .FirstOrDefaultAsync(new Spec<Customer>().Where(c => c.UserId == userId), cancellationToken)
            ?? throw new ForbiddenException("پروفایل مشتری برای این کاربر یافت نشد.", "CUSTOMER_NOT_FOUND");

        var order = await _unitOfWork.Repository<Order>()
            .FirstOrDefaultAsync(
                new Spec<Order>()
                    .Where(o => o.OrderId == orderId)
                    .Include(o => o.OrderItems)
                    .Include(o => o.SellerGroups)
                    .AsTracking(),
                cancellationToken)
            ?? throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");

        if (order.CustomerId != customer.CustomerId)
            throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");

        var group = order.SellerGroups.FirstOrDefault(g => g.OrderSellerGroupId == dto.OrderSellerGroupId)
            ?? throw new NotFoundException("بستهٔ سفارش یافت نشد.", "ORDER_GROUP_NOT_FOUND");

        if (group.Status != SellerGroupStatus.Delivered || group.DeliveredAt is null)
            throw new ConflictException("فقط بستهٔ تحویل‌شده قابل مرجوع است.", "RETURN_NOT_ALLOWED");

        // Phase 17 (Batch 114): در سفارش COD چندفروشنده، تا پیش از تحویل کامل و وصول وجه امکان مرجوعی وجود ندارد.
        if (order.PaymentMethod == OrderPaymentMethod.CashOnDelivery && !order.PaidAtUtc.HasValue)
            throw new ConflictException(
                "مرجوعی سفارش پرداخت در محل (COD) تا پیش از تحویل کامل و وصول وجه مجاز نیست.",
                "RETURN_NOT_ALLOWED");

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var deadline = group.DeliveredAt.Value.AddDays(ReturnWindowDays);
        if (now > deadline)
            throw new ConflictException(
                $"مهلت مرجوعی این بسته ({ReturnWindowDays} روز پس از تحویل) به پایان رسیده است.",
                "RETURN_WINDOW_CLOSED");

        var groupItems = order.OrderItems
            .Where(i => i.OrderSellerGroupId == group.OrderSellerGroupId)
            .ToDictionary(i => i.OrderItemId);

        if (dto.Items.Count == 0)
            throw new UnprocessableEntityException("دست‌کم یک قلم برای مرجوعی لازم است.", "VALIDATION_ERROR");

        var requestedIds = dto.Items.Select(i => i.OrderItemId).ToList();
        if (requestedIds.Count != requestedIds.Distinct().Count())
            throw new UnprocessableEntityException("هر قلم فقط یک بار می‌تواند در درخواست باشد.", "VALIDATION_ERROR");

        // فقط درخواست‌های «در انتظار» رزرو می‌کنند؛ مقدار درخواست‌های تأییدشده قبلاً در
        // OrderItem.ReturnedQuantity نشسته است و دوباره شمردن آن سهم مجاز را دو بار کم می‌کرد.
        var reserved = (await _unitOfWork.Repository<ReturnRequestItem>()
                .ListAsync(
                    new Spec<ReturnRequestItem>()
                        .Where(ri => requestedIds.Contains(ri.OrderItemId)
                                     && ri.ReturnRequest.Status == ReturnRequestStatus.Requested),
                    cancellationToken))
            .GroupBy(ri => ri.OrderItemId)
            .ToDictionary(g => g.Key, g => g.Sum(ri => ri.Quantity));

        var shares = AllocateGroupShares(group, groupItems.Values.ToList());

        var productIds = groupItems.Values.Select(i => i.ProductId).Where(id => id > 0).Distinct().ToList();
        var productRepo = _unitOfWork.Repository<Product>();
        var productUnits = (productRepo is null || productIds.Count == 0)
            ? new Dictionary<int, UnitOfMeasurement>()
            : (await productRepo.ListAsync(new Spec<Product>().Where(p => productIds.Contains(p.ProductId)), cancellationToken))
                .ToDictionary(p => p.ProductId, p => p.Unit);

        var request = new ReturnRequest(order, customer.CustomerId, group, dto.Reason, now);

        foreach (var line in dto.Items)
        {
            if (!groupItems.TryGetValue(line.OrderItemId, out var orderItem))
                throw new UnprocessableEntityException(
                    $"قلم {line.OrderItemId} به این بسته تعلق ندارد.", "RETURN_ITEM_NOT_IN_GROUP");

            if (line.Quantity <= 0)
                throw new UnprocessableEntityException("مقدار مرجوعی باید بزرگ‌تر از صفر باشد.", "VALIDATION_ERROR");

            if (productUnits.TryGetValue(orderItem.ProductId, out var unit))
                OrderQuantity.EnsureValid(unit, line.Quantity);

            reserved.TryGetValue(line.OrderItemId, out var alreadyReserved);
            var available = orderItem.RemainingReturnableQuantity - alreadyReserved;
            if (line.Quantity > available)
                throw new ConflictException(
                    $"مقدار مرجوعی قلم {line.OrderItemId} از باقی‌ماندهٔ قابل مرجوع بیشتر است.",
                    "RETURN_QUANTITY_EXCEEDED");

            var share = shares[line.OrderItemId];
            var refund = line.Quantity == orderItem.Quantity
                ? share.Refund
                : RialMoney.Round(share.Refund * line.Quantity / orderItem.Quantity);
            var clawback = line.Quantity == orderItem.Quantity
                ? share.Clawback
                : RialMoney.Round(share.Clawback * line.Quantity / orderItem.Quantity);

            request.Items.Add(new ReturnRequestItem(
                orderItem.OrderItemId,
                line.Quantity,
                Math.Max(0m, refund),
                Math.Max(0m, clawback),
                now));
        }

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            await _unitOfWork.Repository<ReturnRequest>().AddAsync(request, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            request.ReturnNumber = $"RR{request.ReturnRequestId:D8}";
            _unitOfWork.Repository<ReturnRequest>().Update(request);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            await _auditService.RecordAsync(
                "ReturnRequest.Created",
                nameof(ReturnRequest),
                request.ReturnRequestId.ToString(),
                $"order={order.OrderId} | group={group.OrderSellerGroupId} | items={request.Items.Count} " +
                $"| requestedRefund={request.Items.Sum(i => i.RefundAmount)}",
                cancellationToken);

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }

        _logger.LogInformation(
            "Return request {ReturnRequestId} created for order {OrderId}, group {GroupId}, items {Items}",
            request.ReturnRequestId, order.OrderId, group.OrderSellerGroupId, request.Items.Count);

        return await MapAsync(request, includeSellerAmounts: false, cancellationToken);
    }

    // ==================== خواندن ====================

    public async Task<IReadOnlyList<ReturnRequestDto>> GetForOrderAsync(
        int orderId,
        CancellationToken cancellationToken = default)
    {
        var userId = RequireUserId();
        var isAdmin = await IsSellerAdminAsync(cancellationToken);

        var order = await _unitOfWork.Repository<Order>()
            .FirstOrDefaultAsync(new Spec<Order>().Where(o => o.OrderId == orderId), cancellationToken)
            ?? throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");

        if (!isAdmin)
        {
            var customer = await _unitOfWork.Repository<Customer>()
                .FirstOrDefaultAsync(new Spec<Customer>().Where(c => c.UserId == userId), cancellationToken);

            if (customer is null || order.CustomerId != customer.CustomerId)
                throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");
        }

        var requests = await _unitOfWork.Repository<ReturnRequest>()
            .ListAsync(
                new Spec<ReturnRequest>()
                    .Where(r => r.OrderId == orderId)
                    .Include(r => r.Items)
                    .Include(r => r.OrderSellerGroup)
                    .OrderByDescending(r => r.ReturnRequestId),
                cancellationToken);

        var result = new List<ReturnRequestDto>(requests.Count);
        foreach (var request in requests)
            result.Add(await MapAsync(request, isAdmin, cancellationToken));

        return result;
    }

    public async Task<PagedResult<ReturnRequestDto>> GetQueueAsync(
        ReturnRequestStatus? status,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var userId = RequireUserId();
        var isAdmin = await IsSellerAdminAsync(cancellationToken);

        var spec = new Spec<ReturnRequest>();
        if (!isAdmin)
        {
            var seller = await CurrentSellerAsync(cancellationToken)
                ?? throw new ForbiddenException("کاربر جاری فروشنده نیست.", "NOT_A_SELLER");
            spec.Where(r => r.OrderSellerGroup.SellerId == seller.SellerId);
        }

        if (status.HasValue)
            spec.Where(r => r.Status == status.Value);

        spec.OrderByDescending(r => r.ReturnRequestId);

        (pageNumber, pageSize) = NormalizePaging(pageNumber, pageSize);

        var repository = _unitOfWork.Repository<ReturnRequest>();
        var total = await repository.CountAsync(spec, cancellationToken);
        var items = await repository.ListAsync(
            spec.ApplyPaging((pageNumber - 1) * pageSize, pageSize)
                .Include(r => r.Items)
                .Include(r => r.OrderSellerGroup),
            cancellationToken);

        var mapped = new List<ReturnRequestDto>(items.Count);
        foreach (var item in items)
            mapped.Add(await MapAsync(item, includeSellerAmounts: true, cancellationToken));

        return new PagedResult<ReturnRequestDto>
        {
            Items = mapped,
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total
        };
    }

    // ==================== تصمیم ====================

    public async Task<ReturnRequestDto> DecideAsync(
        int returnRequestId,
        DecideReturnRequestDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var userId = RequireUserId();
        var isAdmin = await IsSellerAdminAsync(cancellationToken);

        var request = await _unitOfWork.Repository<ReturnRequest>()
            .FirstOrDefaultAsync(
                new Spec<ReturnRequest>()
                    .Where(r => r.ReturnRequestId == returnRequestId)
                    .Include(r => r.Items)
                    .Include(r => r.OrderSellerGroup)
                    .AsTracking(),
                cancellationToken)
            ?? throw new NotFoundException("درخواست مرجوعی یافت نشد.", "RETURN_REQUEST_NOT_FOUND");

        if (!isAdmin)
        {
            var seller = await CurrentSellerAsync(cancellationToken);
            if (seller is null || seller.SellerId != request.OrderSellerGroup.SellerId)
                throw new ForbiddenException("این درخواست متعلق به فروشندهٔ دیگری است.", "RETURN_REQUEST_FORBIDDEN");
        }

        if (request.Status != ReturnRequestStatus.Requested)
            throw new ConflictException("این درخواست مرجوعی قبلاً بررسی شده است.", "RETURN_ALREADY_DECIDED");

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        await _unitOfWork.BeginTransactionAsync(cancellationToken);

        try
        {
            if (!dto.Approved)
            {
                request.Reject(userId, dto.Note ?? "rejected", now);
                _unitOfWork.Repository<ReturnRequest>().Update(request);
                await _auditService.RecordAsync(
                    "ReturnRequest.Rejected",
                    nameof(ReturnRequest),
                    request.ReturnRequestId.ToString(),
                    $"order={request.OrderId} | group={request.OrderSellerGroupId} | note={request.DecisionNote ?? "none"}",
                    cancellationToken);
            }
            else
            {
                await ApproveAsync(request, dto, userId, now, cancellationToken);
            }

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw new ConflictException("تغییرات هم‌زمان روی این درخواست مرجوعی رخ داده است. لطفاً دوباره تلاش کنید.", "CONCURRENCY_CONFLICT");
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }

        return await MapAsync(request, includeSellerAmounts: true, cancellationToken);
    }

    private async Task ApproveAsync(
        ReturnRequest request,
        DecideReturnRequestDto dto,
        int userId,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var order = await _unitOfWork.Repository<Order>()
            .FirstOrDefaultAsync(
                new Spec<Order>()
                    .Where(o => o.OrderId == request.OrderId)
                    .Include(o => o.OrderItems)
                    .Include(o => o.SellerGroups)
                    .AsTracking(),
                cancellationToken)
            ?? throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");

        var orderItems = order.OrderItems.ToDictionary(i => i.OrderItemId);
        var requestItemIds = request.Items.Select(i => i.ReturnRequestItemId).ToHashSet();

        foreach (var decision in dto.Items)
        {
            if (!requestItemIds.Contains(decision.ReturnRequestItemId))
                throw new NotFoundException("قلم درخواست مرجوعی یافت نشد.", "RETURN_ITEM_NOT_FOUND");
        }

        var restockDecisions = dto.Items.ToDictionary(i => i.ReturnRequestItemId, i => i.Restock);

        foreach (var item in request.Items)
        {
            if (!orderItems.TryGetValue(item.OrderItemId, out var orderItem))
                throw new NotFoundException("قلم سفارش یافت نشد.", "ORDER_ITEM_NOT_FOUND");

            orderItem.RegisterReturn(item.Quantity);

            var restockRequested = restockDecisions.TryGetValue(item.ReturnRequestItemId, out var value) && value;
            item.Decide(restockRequested);

            var restocked = restockRequested && await IsListingSellableAsync(orderItem.ListingId, cancellationToken);
            if (restocked)
                await _inventoryService.ReleaseAsync(orderItem.ListingId, item.Quantity, cancellationToken);

            item.MarkRestocked(restocked);
            _unitOfWork.Repository<ReturnRequestItem>().Update(item);
        }

        // اگر کل بسته مرجوع شد، بسته (و در صورت تکمیل، سفارش) مرجوع ثبت می‌شود و هزینهٔ ارسال هم برمی‌گردد.
        var group = request.OrderSellerGroup;
        var groupItems = order.OrderItems
            .Where(i => i.OrderSellerGroupId == group.OrderSellerGroupId)
            .ToList();

        var shippingRefund = 0m;
        var groupComplete = groupItems.Count > 0 && groupItems.All(i => i.ReturnedQuantity >= i.Quantity);
        if (groupComplete && group.Status == SellerGroupStatus.Delivered)
        {
            group.MarkReturned();
            _unitOfWork.Repository<OrderSellerGroup>().Update(group);
            shippingRefund = group.ShippingAmount;
        }

        if (order.Status == OrderStatus.Delivered
            && order.SellerGroups.Count > 0
            && order.SellerGroups.All(g => g.Status == SellerGroupStatus.Returned))
        {
            order.MarkReturned();
            _unitOfWork.Repository<Order>().Update(order);
            var historyRepo = _unitOfWork.Repository<OrderStatusHistory>();
            if (historyRepo is not null)
            {
                await historyRepo.AddAsync(new OrderStatusHistory
                {
                    OrderId = order.OrderId,
                    FromStatus = OrderStatus.Delivered,
                    ToStatus = OrderStatus.Returned,
                    ChangedByUserId = userId,
                    Note = string.IsNullOrWhiteSpace(dto.Note) ? "سفارش مرجوع شد." : dto.Note.Trim(),
                    ChangedAtUtc = now
                }, cancellationToken);
            }
        }

        var refund = request.Items.Sum(i => i.RefundAmount) + shippingRefund;
        var clawback = request.Items.Sum(i => i.SellerClawbackAmount) + shippingRefund;

        request.Approve(userId, dto.Note, now);
        request.RecordRefund(refund, clawback, now);
        _unitOfWork.Repository<ReturnRequest>().Update(request);

        var settledToWallet = false;
        if (refund > 0)
        {
            var invoice = await _unitOfWork.Repository<Invoice>().FirstOrDefaultAsync(
                new Spec<Invoice>().Where(i => i.OrderId == order.OrderId).AsTracking(),
                cancellationToken);
            if (invoice is not null)
            {
                invoice.ApplyCredit(refund, now, $"Return {request.ReturnNumber}");
                _unitOfWork.Repository<Invoice>().Update(invoice);
            }

            // Phase 17 (Batch 110/111/114): برای سفارش‌های تسویه‌شده به‌طور کامل از کیف پول، مبلغ مرجوعی خودکار به کیف پول برمی‌گردد و بلافاصله تسویه می‌شود.
            var paidByWalletFull = order.PaidAtUtc.HasValue && order.WalletAmountUsed >= order.TotalAmount && order.TotalAmount > 0m;
            if (paidByWalletFull && !order.WalletRefunded && _walletService is not null)
            {
                var customer = await _unitOfWork.Repository<Customer>().GetByIdAsync(order.CustomerId, cancellationToken);
                if (customer is not null)
                {
                    var alreadyRefunded = await _walletService.GetRefundedAmountForOrderAsync(order.OrderId, cancellationToken);
                    var remainingRefundable = Math.Max(0m, order.WalletAmountUsed - alreadyRefunded);
                    var walletRefundAmount = Math.Min(refund, remainingRefundable);

                    if (walletRefundAmount > 0m)
                    {
                        await _walletService.RefundOrderInTransactionAsync(
                            customer.UserId,
                            order.OrderId,
                            walletRefundAmount,
                            WalletTransactionType.ReturnRefund,
                            $"بازگشت اعتبار کیف پول بابت مرجوعی {request.ReturnNumber}",
                            cancellationToken,
                            deduplicationKey: $"return-refund:{request.ReturnRequestId}");

                        if (walletRefundAmount >= refund)
                        {
                            request.ConfirmRefund($"WALLET:{request.ReturnNumber}", now);
                            settledToWallet = true;
                        }
                    }

                    if (order.Status == OrderStatus.Returned || alreadyRefunded + walletRefundAmount >= order.WalletAmountUsed)
                    {
                        order.WalletRefunded = true;
                        _unitOfWork.Repository<Order>().Update(order);
                    }
                }
            }
        }

        // Batch 64 / 114: برگشت وجه مرجوعی هم مثل برگشت وجه پرداخت در دفتر مالی ثبت می‌شود (با ReturnRequestId یکتا).
        await _ledgerService.PostReturnRefundRequestedAsync(request, order, group, cancellationToken, refundedToWallet: settledToWallet);

        if (clawback > 0)
        {
            var debt = new SellerDebt
            {
                SellerId = group.SellerId,
                OrderSellerGroupId = group.OrderSellerGroupId,
                OriginalAmount = clawback,
                Reason = $"Return {request.ReturnNumber} clawback (order {request.OrderId}, group {request.OrderSellerGroupId})",
                CreatedAtUtc = now
            };
            await _unitOfWork.Repository<SellerDebt>().AddAsync(debt, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _ledgerService.PostSellerDebtCreatedAsync(debt, cancellationToken);
        }

        await _auditService.RecordAsync(
            "ReturnRequest.Approved",
            nameof(ReturnRequest),
            request.ReturnRequestId.ToString(),
            $"order={request.OrderId} | group={request.OrderSellerGroupId} | refund={refund} | sellerClawback={clawback} " +
            $"| shippingRefund={shippingRefund} | groupComplete={groupComplete} | note={request.DecisionNote ?? "none"}",
            cancellationToken);

        _logger.LogWarning(
            "Return {ReturnNumber} approved: order {OrderId}, refund {Refund} IRR, seller clawback {Clawback} IRR, groupComplete={GroupComplete}",
            request.ReturnNumber, request.OrderId, refund, clawback, groupComplete);
    }

    // ==================== تأیید برگشت وجه ====================

    public async Task<ReturnRequestDto> ConfirmRefundAsync(
        int returnRequestId,
        ConfirmReturnRefundDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (!await _currentUser.HasPermissionAsync(PermissionCodes.AdminFull, cancellationToken))
            throw new ForbiddenException("تأیید برگشت وجه مرجوعی فقط توسط ادمین انجام می‌شود.", "FORBIDDEN");

        if (string.IsNullOrWhiteSpace(dto.BankReference))
            throw new UnprocessableEntityException("شمارهٔ پیگیری بانکی برگشت وجه الزامی است.", "VALIDATION_ERROR");

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var request = await _unitOfWork.Repository<ReturnRequest>()
                .FirstOrDefaultAsync(
                    new Spec<ReturnRequest>()
                        .Where(r => r.ReturnRequestId == returnRequestId)
                        .Include(r => r.Items)
                        .Include(r => r.OrderSellerGroup)
                        .AsTracking(),
                    cancellationToken)
                ?? throw new NotFoundException("درخواست مرجوعی یافت نشد.", "RETURN_REQUEST_NOT_FOUND");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var refundedAt = dto.RefundedAtUtc?.ToUniversalTime();

            if (refundedAt > now.AddMinutes(5))
                throw new UnprocessableEntityException("تاریخ برگشت وجه نمی‌تواند در آینده باشد.", "VALIDATION_ERROR");

            request.ConfirmRefund(dto.BankReference, now, refundedAt);
            _unitOfWork.Repository<ReturnRequest>().Update(request);

            // Batch 64: حرکت واقعی پول در دفتر مالی.
            await _ledgerService.PostReturnRefundConfirmedAsync(request, cancellationToken);

            await _auditService.RecordAsync(
                "ReturnRequest.RefundConfirmed",
                nameof(ReturnRequest),
                request.ReturnRequestId.ToString(),
                $"order={request.OrderId} | amount={request.RefundAmount} | bankReference={request.RefundReference} " +
                $"| refundedAtUtc={request.RefundedAtUtc:O} | note={dto.Note ?? "none"} | MONEY_MOVED_MANUALLY=true",
                cancellationToken);

            if (_outbox is not null)
                await _outbox.EnqueueReturnRefundConfirmedAsync(request, cancellationToken);

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);

            _logger.LogInformation(
                "Return refund for {ReturnNumber} confirmed with bank reference {Reference}",
                request.ReturnNumber, request.RefundReference);

            return await MapAsync(request, includeSellerAmounts: true, cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw new ConflictException("تغییرات هم‌زمان روی این درخواست مرجوعی رخ داده است. لطفاً دوباره تلاش کنید.", "CONCURRENCY_CONFLICT");
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    // ==================== ابزارها ====================

    private sealed record ItemShare(decimal Refund, decimal Clawback);

    /// <summary>
    /// سهم هر قلم را از مبالغ سطح گروه (تخفیف، تخفیف فروشنده و کمیسیون) به‌صورت ریال کامل و بدون
    /// باقی‌مانده تقسیم می‌کند. باقی‌ماندهٔ گرد کردن به آخرین قلم می‌رسد تا جمع دقیقاً برابر مبلغ گروه باشد.
    /// </summary>
    private static Dictionary<int, ItemShare> AllocateGroupShares(
        OrderSellerGroup group,
        IReadOnlyList<OrderItem> items)
    {
        var result = new Dictionary<int, ItemShare>(items.Count);
        if (items.Count == 0)
            return result;

        var weights = items.Select(i => i.TotalPrice).ToList();
        var discount = Allocate(group.DiscountAmount, weights);
        var sellerFunded = Allocate(group.SellerFundedDiscount, weights);
        var commission = Allocate(group.CommissionAmount, weights);

        var shares = new List<ItemShare>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var refund = Math.Max(0m, items[i].TotalPrice - discount[i]);
            var clawback = Math.Max(0m, items[i].TotalPrice - sellerFunded[i] - commission[i]);
            shares.Add(new ItemShare(refund, clawback));
        }

        // هنگام تقسیم جزئی، جمع سهم‌ها ممکن است یک ریال با مبلغ کل فاصله بگیرد؛ باقی‌مانده به بزرگ‌ترین
        // قلم داده می‌شود تا هیچ ریالی گم نشود.
        var refundRemainder = items.Sum(i => i.TotalPrice) - group.DiscountAmount - shares.Sum(s => s.Refund);
        var clawbackRemainder = items.Sum(i => i.TotalPrice)
                                - group.SellerFundedDiscount - group.CommissionAmount
                                - shares.Sum(s => s.Clawback);
        if (items.Count > 0 && (refundRemainder != 0 || clawbackRemainder != 0))
        {
            var largest = 0;
            for (var i = 1; i < items.Count; i++)
            {
                if (items[i].TotalPrice > items[largest].TotalPrice)
                    largest = i;
            }

            var adjusted = shares[largest];
            shares[largest] = new ItemShare(
                Math.Max(0m, adjusted.Refund + refundRemainder),
                Math.Max(0m, adjusted.Clawback + clawbackRemainder));
        }

        for (var i = 0; i < items.Count; i++)
            result[items[i].OrderItemId] = shares[i];

        return result;
    }

    /// <summary>تقسیم مبلغ کل به نسبت وزن‌ها؛ کف هر سهم و باقی‌مانده روی آخرین قلم.</summary>
    private static decimal[] Allocate(decimal total, IReadOnlyList<decimal> weights)
    {
        var result = new decimal[weights.Count];
        if (weights.Count == 0 || total <= 0)
            return result;

        var sum = weights.Sum();
        if (sum <= 0)
        {
            result[^1] = total;
            return result;
        }

        var assigned = 0m;
        for (var i = 0; i < weights.Count; i++)
        {
            var share = i == weights.Count - 1
                ? total - assigned
                : decimal.Floor(total * weights[i] / sum);
            result[i] = share;
            assigned += share;
        }

        return result;
    }

    /// <summary>Listing فقط وقتی قابل‌فروش است که خودش، فروشنده، واریانت و محصول فعال و تأییدشده باشند.</summary>
    private async Task<bool> IsListingSellableAsync(int listingId, CancellationToken cancellationToken)
    {
        var listing = await _unitOfWork.Repository<SellerProduct>()
            .FirstOrDefaultAsync(
                new Spec<SellerProduct>()
                    .Where(l => l.ListingId == listingId)
                    .Include(l => l.Seller),
                cancellationToken);

        if (listing is null
            || listing.Status != SellerProductStatus.Active
            || listing.Seller is null
            || listing.Seller.Status != SellerStatus.Approved
            || !listing.Seller.IsActive)
            return false;

        return await _unitOfWork.Repository<ProductVariant>()
            .AnyAsync(v => v.VariantId == listing.VariantId && v.IsActive && v.Product.IsActive, cancellationToken);
    }

    private async Task<ReturnRequestDto> MapAsync(
        ReturnRequest request,
        bool includeSellerAmounts,
        CancellationToken cancellationToken)
    {
        var orderItemIds = request.Items.Select(i => i.OrderItemId).Distinct().ToList();
        var orderItems = orderItemIds.Count == 0
            ? new Dictionary<int, OrderItem>()
            : (await _unitOfWork.Repository<OrderItem>()
                    .ListAsync(new Spec<OrderItem>().Where(i => orderItemIds.Contains(i.OrderItemId)), cancellationToken))
                .ToDictionary(i => i.OrderItemId);

        return new ReturnRequestDto
        {
            ReturnRequestId = request.ReturnRequestId,
            ReturnNumber = request.ReturnNumber,
            OrderId = request.OrderId,
            OrderSellerGroupId = request.OrderSellerGroupId,
            SellerId = request.OrderSellerGroup?.SellerId ?? 0,
            Status = request.Status,
            Reason = request.Reason,
            RequestedAtUtc = request.RequestedAtUtc,
            DecidedAtUtc = request.DecidedAtUtc,
            DecidedByUserId = request.DecidedByUserId,
            DecisionNote = request.DecisionNote,
            RefundAmount = request.RefundAmount,
            SellerClawbackAmount = includeSellerAmounts ? request.SellerClawbackAmount : null,
            RefundRequestedAtUtc = request.RefundRequestedAtUtc,
            RefundedAtUtc = request.RefundedAtUtc,
            RefundReference = request.RefundReference,
            Items = request.Items
                .OrderBy(i => i.ReturnRequestItemId)
                .Select(item =>
                {
                    orderItems.TryGetValue(item.OrderItemId, out var orderItem);
                    return new ReturnRequestItemDto
                    {
                        ReturnRequestItemId = item.ReturnRequestItemId,
                        OrderItemId = item.OrderItemId,
                        ProductName = orderItem?.ProductName,
                        VariantName = orderItem?.VariantName,
                        Quantity = item.Quantity,
                        RefundAmount = item.RefundAmount,
                        SellerClawbackAmount = includeSellerAmounts ? item.SellerClawbackAmount : null,
                        Restock = item.Restock,
                        Restocked = item.Restocked
                    };
                })
                .ToList()
        };
    }

    private int RequireUserId()
        => _currentUser.TryGetCurrentUserId()
           ?? throw new UnauthorizedException("برای این عملیات باید وارد حساب کاربری شوید.", "UNAUTHENTICATED");

    private Task<bool> IsSellerAdminAsync(CancellationToken cancellationToken)
        => _currentUser.HasPermissionAsync(PermissionCodes.SellerManage, cancellationToken);

    private async Task<Seller?> CurrentSellerAsync(CancellationToken cancellationToken)
    {
        var userId = _currentUser.TryGetCurrentUserId();
        return userId is null
            ? null
            : await _unitOfWork.Repository<Seller>()
                .FirstOrDefaultAsync(new Spec<Seller>().Where(s => s.UserId == userId.Value), cancellationToken);
    }

    private static (int PageNumber, int PageSize) NormalizePaging(int pageNumber, int pageSize)
        => (Math.Max(1, pageNumber), Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, MaxPageSize));
}