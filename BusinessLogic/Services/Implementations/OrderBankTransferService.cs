using Application.Common.Constants;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using Application.Options;
using AutoMapper;
using BusinessLogic.DTOs.Order;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BusinessLogic.Services.Implementations;

/// <summary>Phase 17 (Batch 108/110): پیاده‌سازی ثبت فیش، آپلود امن تصویر فیش و تأیید ادمین برای سفارش‌های کارت‌به‌کارت.</summary>
public sealed class OrderBankTransferService : IOrderBankTransferService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMapper _mapper;
    private readonly ICurrentUserService _currentUser;
    private readonly ILedgerService _ledgerService;
    private readonly IStorageService _storage;
    private readonly StorageSettings _storageSettings;
    private readonly ProductImageUrlOptions _urlOptions;
    private readonly IReceiptNumberGenerator? _receiptNumberGenerator;
    private readonly INotificationOutboxService? _outbox;
    private readonly TimeProvider _timeProvider;

    public OrderBankTransferService(
        IUnitOfWork unitOfWork,
        IMapper mapper,
        ICurrentUserService currentUser,
        ILedgerService ledgerService,
        IStorageService storage,
        IOptions<StorageSettings> storageSettings,
        IOptions<ProductImageUrlOptions> urlOptions,
        TimeProvider? timeProvider = null,
        IReceiptNumberGenerator? receiptNumberGenerator = null,
        INotificationOutboxService? outbox = null)
    {
        _unitOfWork = unitOfWork;
        _mapper = mapper;
        _currentUser = currentUser;
        _ledgerService = ledgerService;
        _storage = storage;
        _storageSettings = storageSettings.Value;
        _urlOptions = urlOptions.Value;
        _receiptNumberGenerator = receiptNumberGenerator;
        _outbox = outbox;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<OrderDto> SubmitReceiptAsync(
        int orderId,
        SubmitBankTransferReceiptDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (string.IsNullOrWhiteSpace(dto.Reference))
            throw new UnprocessableEntityException("شماره پیگیری/ارجاع فیش واریز الزامی است.", "VALIDATION_ERROR");

        var reference = dto.Reference.Trim();
        if (reference.Length > 120)
            throw new UnprocessableEntityException("شماره پیگیری نباید بیش از ۱۲۰ کاراکتر باشد.", "VALIDATION_ERROR");

        var receiptUrl = string.IsNullOrWhiteSpace(dto.ReceiptImageUrl) ? null : dto.ReceiptImageUrl.Trim();
        if (receiptUrl is not null)
        {
            if (receiptUrl.Length > 500)
                throw new UnprocessableEntityException("نشانی تصویر فیش بیش از حد مجاز است.", "VALIDATION_ERROR");

            EnsureReceiptUrlAllowed(receiptUrl);
        }

        var order = await GetSubmittableOwnedOrderAsync(orderId, cancellationToken);
        var previousUrl = order.BankTransferReceiptUrl;

        order.BankTransferReceiptReference = reference;
        order.BankTransferReceiptUrl = receiptUrl;
        order.BankTransferSubmittedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;

        _unitOfWork.Repository<Order>().Update(order);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        // Phase 17 (Batch 116): حذف فایل خصوصی قبلی هنگام جایگزینی با نشانی خارجی یا null.
        if (!string.IsNullOrWhiteSpace(previousUrl)
            && previousUrl.StartsWith("private:", StringComparison.Ordinal)
            && !string.Equals(previousUrl, receiptUrl, StringComparison.Ordinal))
        {
            await _storage.DeletePrivateAsync(previousUrl["private:".Length..], CancellationToken.None);
        }

        return _mapper.Map<OrderDto>(order);
    }

    public async Task<OrderDto> UploadReceiptAsync(
        int orderId,
        string? reference,
        Stream content,
        string fileName,
        string contentType,
        long fileLength,
        CancellationToken cancellationToken = default)
    {
        if (fileLength <= 0)
            throw new BusinessException("فایلی ارسال نشده است.", "FILE_REQUIRED");

        if (fileLength > _storageSettings.MaxFileSizeBytes)
            throw new BusinessException(
                $"حجم فایل حداکثر {_storageSettings.MaxFileSizeBytes / 1024 / 1024} مگابایت است.",
                "FILE_TOO_LARGE");

        var trimmedRef = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();
        if (trimmedRef is not null && trimmedRef.Length > 120)
            throw new UnprocessableEntityException("شماره پیگیری نباید بیش از ۱۲۰ کاراکتر باشد.", "VALIDATION_ERROR");

        // Validate ownership and order state BEFORE storing the file.
        var order = await GetSubmittableOwnedOrderAsync(orderId, cancellationToken);
        var previousUrl = order.BankTransferReceiptUrl;

        // Phase 17 (Batch 112): ذخیره در پوشهٔ خصوصی خارج از wwwroot؛ فایل قبلی پس از ثبت موفق پاک می‌شود.
        var storedKey = await _storage.SavePrivateAsync(content, fileName, contentType, cancellationToken);
        try
        {
            if (trimmedRef is not null)
                order.BankTransferReceiptReference = trimmedRef;

            order.BankTransferReceiptUrl = $"private:{storedKey}";
            order.BankTransferSubmittedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;

            _unitOfWork.Repository<Order>().Update(order);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            if (!string.IsNullOrWhiteSpace(previousUrl) && previousUrl.StartsWith("private:", StringComparison.Ordinal))
                await _storage.DeletePrivateAsync(previousUrl["private:".Length..], CancellationToken.None);

            return _mapper.Map<OrderDto>(order);
        }
        catch
        {
            await _storage.DeletePrivateAsync(storedKey, CancellationToken.None);
            throw;
        }
    }

    public async Task<(Stream Stream, string ContentType, string FileName)> GetReceiptFileAsync(
        int orderId,
        CancellationToken cancellationToken = default)
    {
        var order = await _unitOfWork.Repository<Order>()
            .FirstOrDefaultAsync(new Spec<Order>().Where(o => o.OrderId == orderId), cancellationToken);

        if (order is null)
            throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");

        var canReadAll = await _currentUser.HasPermissionAsync(PermissionCodes.AdminFull, cancellationToken)
                         || await _currentUser.HasPermissionAsync(PermissionCodes.FinanceRead, cancellationToken)
                         || await _currentUser.HasPermissionAsync(PermissionCodes.OrdersRead, cancellationToken);

        if (!canReadAll)
        {
            var userId = _currentUser.TryGetCurrentUserId();
            var customer = userId.HasValue
                ? await _unitOfWork.Repository<Customer>()
                    .FirstOrDefaultAsync(new Spec<Customer>().Where(c => c.UserId == userId.Value), cancellationToken)
                : null;

            if (customer is null || order.CustomerId != customer.CustomerId)
                throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");
        }

        if (string.IsNullOrWhiteSpace(order.BankTransferReceiptUrl)
            || !order.BankTransferReceiptUrl.StartsWith("private:", StringComparison.Ordinal))
        {
            throw new NotFoundException("تصویر فیش واریزی برای این سفارش یافت نشد.", "NOT_FOUND");
        }

        var storedKey = order.BankTransferReceiptUrl["private:".Length..];
        var opened = await _storage.OpenPrivateReadAsync(storedKey, cancellationToken);
        if (opened is null)
            throw new NotFoundException("فایل تصویر فیش یافت نشد.", "NOT_FOUND");

        return opened.Value;
    }

    public async Task<OrderDto> ConfirmAsync(
        int orderId,
        ConfirmBankTransferDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var order = await _unitOfWork.Repository<Order>()
                .FirstOrDefaultAsync(
                    new Spec<Order>()
                        .Where(o => o.OrderId == orderId)
                        .Include(o => o.OrderItems)
                        .Include(o => o.SellerGroups)
                        .AsTracking(),
                    cancellationToken)
                ?? throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");

            if (order.PaymentMethod != OrderPaymentMethod.BankTransfer)
                throw new ConflictException("روش پرداخت این سفارش کارت‌به‌کارت نیست.", "ORDER_NOT_BANK_TRANSFER");

            if (order.PaidAtUtc.HasValue)
                throw new ConflictException("واریز این سفارش قبلاً تأیید شده است.", "ORDER_ALREADY_PAID");

            if (order.Status != OrderStatus.Pending)
                throw new ConflictException("فقط سفارش در انتظار تأیید قابل تأیید واریز است.", "ORDER_NOT_PENDING");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            order.MarkPaid(now);
            order.Confirm();

            foreach (var group in order.SellerGroups)
            {
                if (group.Status == SellerGroupStatus.Pending)
                {
                    group.ApplyCommission();
                    _unitOfWork.Repository<OrderSellerGroup>().Update(group);
                }
            }

            var receipt = await PaymentSupport.EnsureInvoiceAsync(
                _unitOfWork, _receiptNumberGenerator, _timeProvider, order, cancellationToken, saveChanges: false);
            if (receipt.Status != InvoiceStatus.Paid)
            {
                receipt.MarkAsPaid(now);
                _unitOfWork.Repository<Invoice>().Update(receipt);
            }

            await _unitOfWork.Repository<OrderStatusHistory>().AddAsync(new OrderStatusHistory
            {
                OrderId = order.OrderId,
                FromStatus = OrderStatus.Pending,
                ToStatus = OrderStatus.Processing,
                ChangedByUserId = _currentUser.TryGetCurrentUserId(),
                Note = string.IsNullOrWhiteSpace(dto.Note)
                    ? "واریز کارت‌به‌کارت توسط ادمین تأیید شد."
                    : dto.Note.Trim(),
                ChangedAtUtc = now
            }, cancellationToken);

            await _ledgerService.PostBankTransferConfirmedAsync(order, now, cancellationToken);

            if (_outbox is not null)
                await _outbox.EnqueueOrderPaidAsync(order, order.TotalAmount, cancellationToken);

            _unitOfWork.Repository<Order>().Update(order);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);

            return _mapper.Map<OrderDto>(order);
        }
        catch (DbUpdateConcurrencyException)
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw new ConflictException("تغییرات هم‌زمان رخ داده است. لطفاً دوباره تلاش کنید.", "CONCURRENCY_CONFLICT");
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task<Order> GetSubmittableOwnedOrderAsync(int orderId, CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetCurrentUserId();
        var customer = await _unitOfWork.Repository<Customer>()
            .FirstOrDefaultAsync(new Spec<Customer>().Where(c => c.UserId == userId), cancellationToken);

        var order = await _unitOfWork.Repository<Order>()
            .FirstOrDefaultAsync(new Spec<Order>().Where(o => o.OrderId == orderId).AsTracking(), cancellationToken);

        if (order is null || customer is null || order.CustomerId != customer.CustomerId)
            throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");

        if (order.PaymentMethod != OrderPaymentMethod.BankTransfer)
            throw new ConflictException("روش پرداخت این سفارش کارت‌به‌کارت نیست.", "ORDER_NOT_BANK_TRANSFER");

        if (order.Status != OrderStatus.Pending)
            throw new ConflictException("امکان ثبت فیش فقط برای سفارش‌های در انتظار تأیید وجود دارد.", "ORDER_NOT_PENDING");

        if (order.PaidAtUtc.HasValue)
            throw new ConflictException("واریز این سفارش قبلاً تأیید شده است.", "ORDER_ALREADY_PAID");

        return order;
    }

    /// <summary>فقط مسیر آپلود محلی فروشگاه یا آدرس مطلق https مجاز (بدون UserInfo و پورت غیرپیش‌فرض) پذیرفته می‌شود.</summary>
    private void EnsureReceiptUrlAllowed(string url)
    {
        var localPrefix = _storageSettings.PublicBaseUrl.TrimEnd('/') + "/";
        if (url.StartsWith(localPrefix, StringComparison.OrdinalIgnoreCase) && !url.Contains("..", StringComparison.Ordinal))
            return;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || string.IsNullOrEmpty(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !uri.IsDefaultPort)
            throw new UnprocessableEntityException(
                "نشانی تصویر فیش باید مسیر آپلود فروشگاه یا یک آدرس مطلق https معتبر باشد.",
                "VALIDATION_ERROR");

        if (_urlOptions.AllowedExternalHosts is { Length: > 0 })
        {
            var allowed = _urlOptions.AllowedExternalHosts
                .Where(ProductImageUrlOptions.IsValidHost)
                .Select(h => new Uri("https://" + h).IdnHost);

            if (!allowed.Contains(uri.IdnHost, StringComparer.OrdinalIgnoreCase))
                throw new UnprocessableEntityException(
                    "میزبان تصویر فیش در فهرست مجاز فروشگاه نیست.",
                    "IMAGE_HOST_NOT_ALLOWED");
        }
    }
}