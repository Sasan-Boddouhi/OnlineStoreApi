using Application.Common.Constants;
using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using Application.Options;
using BusinessLogic.DTOs.ProxyOrder;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Phase 18 (Batch 118) — پیاده‌سازی سفارش خرید با لینک از خارج (ترکیه/بین‌المللی) با محاسبه و قفل نرخ سمت سرور،
/// فیش کارت‌به‌کارت خصوصی، تأیید/اصلاح/رد توسط ادمین، رهگیری خرید دستی و بازگشت وجه به کیف پول.
/// </summary>
public sealed class ProxyOrderService : IProxyOrderService
{
    private static readonly ProxyOrderWeightPresetDto[] DefaultWeightPresets =
    [
        new() { Label = "تی‌شرت / تاپ / شال (۳۰۰ گرم)", Grams = 300 },
        new() { Label = "شلوار / پیراهن / لباس (۵۰۰ گرم)", Grams = 500 },
        new() { Label = "کیف / اکسسوری (۷۰۰ گرم)", Grams = 700 },
        new() { Label = "کفش / کتونی (۱۰۰۰ گرم)", Grams = 1000 },
        new() { Label = "کاپشن / بوت / پالتو (۱۲۰۰ گرم)", Grams = 1200 }
    ];

    private static readonly string[] PopularStores =
    [
        "Trendyol", "Zara TR", "Mango TR", "Bershka", "Pull&Bear", "Stradivarius",
        "LC Waikiki", "DeFacto", "Koton", "Adidas TR", "Nike TR", "Hepsiburada", "Amazon TR"
    ];

    private readonly IUnitOfWork _unitOfWork;
    private readonly IExchangeRateService _exchangeRates;
    private readonly IStoreSettingsService _storeSettings;
    private readonly IWalletService _walletService;
    private readonly IAuditService _auditService;
    private readonly ICurrentUserService _currentUser;
    private readonly IStorageService _storage;
    private readonly StorageSettings _storageSettings;
    private readonly ProductImageUrlOptions _urlOptions;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ProxyOrderService> _logger;

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    public ProxyOrderService(
        IUnitOfWork unitOfWork,
        IExchangeRateService exchangeRates,
        IStoreSettingsService storeSettings,
        IWalletService walletService,
        IAuditService auditService,
        ICurrentUserService currentUser,
        IStorageService storage,
        IOptions<StorageSettings> storageSettings,
        IOptions<ProductImageUrlOptions> urlOptions,
        IHttpClientFactory httpClientFactory,
        TimeProvider timeProvider,
        ILogger<ProxyOrderService> logger)
    {
        _unitOfWork = unitOfWork;
        _exchangeRates = exchangeRates;
        _storeSettings = storeSettings;
        _walletService = walletService;
        _auditService = auditService;
        _currentUser = currentUser;
        _storage = storage;
        _storageSettings = storageSettings.Value;
        _urlOptions = urlOptions.Value;
        _httpClientFactory = httpClientFactory;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<ProxyOrderPublicConfigDto> GetPublicConfigAsync(CancellationToken cancellationToken = default)
    {
        var store = await _storeSettings.GetSettingsAsync(cancellationToken);
        var settings = await GetOrInitSettingsAsync(tracking: false, cancellationToken);

        return new ProxyOrderPublicConfigDto
        {
            Enabled = store.EnableProxyOrders,
            AllowedCurrencies = SplitCsv(settings.AllowedCurrenciesCsv).Select(c => c.ToUpperInvariant()).ToList(),
            DefaultServiceFeePercent = settings.DefaultServiceFeePercent,
            MinServiceFeeRial = settings.MinServiceFeeRial,
            EstimatedShippingBaseRial = settings.EstimatedShippingBaseRial,
            InternationalShippingPerKgRial = settings.InternationalShippingPerKgRial,
            CardToCardRoundingStepRial = settings.CardToCardRoundingStepRial,
            QuoteExpiryMinutes = settings.QuoteExpiryMinutes,
            EnableUrlPriceDetection = settings.EnableUrlPriceDetection,
            AllowedDomains = SplitCsv(settings.AllowedDomainsCsv).Select(d => d.ToLowerInvariant()).ToList(),
            EstimatedDeliveryDaysMin = settings.EstimatedDeliveryDaysMin,
            EstimatedDeliveryDaysMax = settings.EstimatedDeliveryDaysMax,
            TermsAndDisclaimer = settings.TermsAndDisclaimer,
            BankTransferInstructions = store.EnableProxyOrders ? store.BankTransferInstructions : null,
            WeightPresets = DefaultWeightPresets.ToList(),
            PopularStores = PopularStores.ToList()
        };
    }

    public async Task<ProxyOrderSettingsDto> GetAdminSettingsAsync(CancellationToken cancellationToken = default)
        => MapSettings(await GetOrInitSettingsAsync(tracking: false, cancellationToken));

    public async Task<ProxyOrderSettingsDto> UpdateAdminSettingsAsync(ProxyOrderSettingsDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var settings = await GetOrInitSettingsAsync(tracking: true, cancellationToken);
        settings.AllowedCurrenciesCsv = string.IsNullOrWhiteSpace(dto.AllowedCurrenciesCsv)
            ? "TRY,USD,EUR"
            : string.Join(",", SplitCsv(dto.AllowedCurrenciesCsv).Select(c => c.ToUpperInvariant()).Distinct());
        settings.DefaultServiceFeePercent = dto.DefaultServiceFeePercent;
        settings.MinServiceFeeRial = RialMoney.Round(dto.MinServiceFeeRial);
        settings.EstimatedShippingBaseRial = RialMoney.Round(dto.EstimatedShippingBaseRial);
        settings.InternationalShippingPerKgRial = RialMoney.Round(dto.InternationalShippingPerKgRial);
        settings.CardToCardRoundingStepRial = Math.Max(1m, RialMoney.Round(dto.CardToCardRoundingStepRial));
        settings.QuoteExpiryMinutes = Math.Clamp(dto.QuoteExpiryMinutes, 5, 1440);
        settings.EnableUrlPriceDetection = dto.EnableUrlPriceDetection;
        settings.AllowedDomainsCsv = string.IsNullOrWhiteSpace(dto.AllowedDomainsCsv) ? null : dto.AllowedDomainsCsv.Trim();
        settings.EstimatedDeliveryDaysMin = Math.Clamp(dto.EstimatedDeliveryDaysMin, 1, 180);
        settings.EstimatedDeliveryDaysMax = Math.Max(settings.EstimatedDeliveryDaysMin, Math.Clamp(dto.EstimatedDeliveryDaysMax, 1, 180));
        settings.TermsAndDisclaimer = string.IsNullOrWhiteSpace(dto.TermsAndDisclaimer) ? null : dto.TermsAndDisclaimer.Trim();
        settings.UpdatedAtUtc = UtcNow;

        _unitOfWork.Repository<ProxyOrderSettings>().Update(settings);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return MapSettings(settings);
    }

    public async Task<InspectProxyUrlResultDto> InspectUrlAsync(string url, CancellationToken cancellationToken = default)
    {
        await EnsureEnabledAsync(cancellationToken);
        var settings = await GetOrInitSettingsAsync(tracking: false, cancellationToken);
        var (normalizedUrl, domain, storeName, guessedCurrency) = UrlProductInspector.ClassifyUrl(url);
        EnsureDomainAllowed(domain, settings);

        if (!settings.EnableUrlPriceDetection)
        {
            return new InspectProxyUrlResultDto
            {
                Detected = false,
                NormalizedUrl = normalizedUrl,
                Domain = domain,
                StoreName = storeName,
                CurrencyCode = guessedCurrency,
                FallbackReason = "detection_disabled",
                MessageFa = "تشخیص خودکار لینک غیرفعال است؛ لطفاً قیمت و واحد پول را دستی وارد کنید."
            };
        }

        return await UrlProductInspector.InspectAsync(_httpClientFactory, normalizedUrl, timeoutSeconds: 6, _logger, cancellationToken);
    }

    public async Task<ProxyQuoteDto> QuoteAsync(ProxyQuoteRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureEnabledAsync(cancellationToken);

        var settings = await GetOrInitSettingsAsync(tracking: false, cancellationToken);
        var currency = EnsureCurrencyAllowed(request.CurrencyCode, settings);
        var rate = await _exchangeRates.GetEffectiveRateAsync(currency, cancellationToken);
        var now = UtcNow;

        return BuildQuote(request.UnitForeignPrice, request.Quantity, request.EstimatedWeightGrams, currency, rate, settings, now);
    }

    public async Task<ProxyOrderDto> CreateAsync(CreateProxyOrderDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        await EnsureEnabledAsync(cancellationToken);

        var userId = _currentUser.GetCurrentUserId();
        var settings = await GetOrInitSettingsAsync(tracking: false, cancellationToken);
        var store = await _storeSettings.GetSettingsAsync(cancellationToken);

        var (normalizedUrl, domain, _, _) = UrlProductInspector.ClassifyUrl(dto.ProductUrl);
        EnsureDomainAllowed(domain, settings);

        var currency = EnsureCurrencyAllowed(dto.CurrencyCode, settings);
        var rate = await _exchangeRates.GetEffectiveRateAsync(currency, cancellationToken);
        var now = UtcNow;
        var quote = BuildQuote(dto.UnitForeignPrice, dto.Quantity, dto.EstimatedWeightGrams, currency, rate, settings, now);

        var (fullName, address, phone, province, city, postalCode) = await ResolveShippingSnapshotAsync(userId, dto, cancellationToken);

        var order = new ProxyOrder
        {
            OrderNumber = $"PX-TMP-{Guid.NewGuid():N}"[..24],
            UserId = userId,
            Status = ProxyOrderStatus.AwaitingPayment,
            ProductUrl = normalizedUrl,
            StoreDomain = domain,
            ProductTitle = NormalizeOptional(dto.ProductTitle, 250),
            ProductImageUrl = NormalizeSafeImageUrl(dto.ProductImageUrl),
            SelectedSize = NormalizeOptional(dto.SelectedSize, 80),
            SelectedColor = NormalizeOptional(dto.SelectedColor, 80),
            CustomerNotes = NormalizeOptional(dto.CustomerNotes, 1000),
            Quantity = quote.Quantity,
            EstimatedWeightGrams = quote.EstimatedWeightGrams,
            CurrencyCode = quote.CurrencyCode,
            UnitForeignPrice = quote.UnitForeignPrice,
            LockedRateRial = quote.EffectiveRateRial,
            RateSource = quote.RateSource,
            RateLockedAtUtc = now,
            QuoteExpiresAtUtc = quote.QuoteExpiresAtUtc,
            ItemsRial = quote.ItemsRial,
            ServiceFeeRial = quote.ServiceFeeRial,
            EstimatedShippingRial = quote.EstimatedShippingRial,
            TotalPayableRial = quote.TotalPayableRial,
            ShippingFullName = fullName,
            ShippingAddress = address,
            ShippingPhoneNumber = phone,
            ShippingProvince = province,
            ShippingCity = city,
            ShippingPostalCode = postalCode,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            await _unitOfWork.Repository<ProxyOrder>().AddAsync(order, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            order.OrderNumber = $"PX-{order.ProxyOrderId:D7}";
            _unitOfWork.Repository<ProxyOrder>().Update(order);

            await AddHistoryAsync(order.ProxyOrderId, ProxyOrderStatus.AwaitingPayment, ProxyOrderStatus.AwaitingPayment,
                userId, "ثبت درخواست خرید با لینک و قفل نرخ ارز", now, cancellationToken);

            await _auditService.RecordAsync(
                "ProxyOrder.Created",
                nameof(ProxyOrder),
                order.ProxyOrderId.ToString(),
                $"number={order.OrderNumber} | domain={order.StoreDomain} | {order.UnitForeignPrice} {order.CurrencyCode} x{order.Quantity} | total={order.TotalPayableRial}",
                cancellationToken);

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }

        return await GetByIdInternalAsync(order.ProxyOrderId, userId, isAdmin: false, store.BankTransferInstructions, cancellationToken);
    }

    public async Task<PagedResult<ProxyOrderDto>> GetMyOrdersAsync(int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default)
    {
        var userId = _currentUser.GetCurrentUserId();
        var store = await _storeSettings.GetSettingsAsync(cancellationToken);
        (pageNumber, pageSize) = NormalizePage(pageNumber, pageSize);

        var spec = new Spec<ProxyOrder>()
            .Where(o => o.UserId == userId)
            .OrderByDescending(o => o.CreatedAtUtc)
            .ThenByDescending(o => o.ProxyOrderId);

        var repo = _unitOfWork.Repository<ProxyOrder>();
        var total = await repo.CountAsync(spec, cancellationToken);
        var rows = await repo.ListAsync(
            spec.Include(o => o.StatusHistory).ApplyPaging((pageNumber - 1) * pageSize, pageSize),
            cancellationToken);

        return new PagedResult<ProxyOrderDto>
        {
            Items = rows.Select(o => MapOrder(o, store.BankTransferInstructions)).ToList(),
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total
        };
    }

    public async Task<ProxyOrderDto> GetByIdAsync(int proxyOrderId, CancellationToken cancellationToken = default)
    {
        var userId = _currentUser.GetCurrentUserId();
        var isAdmin = await _currentUser.HasPermissionAsync(PermissionCodes.AdminFull, cancellationToken);
        var store = await _storeSettings.GetSettingsAsync(cancellationToken);

        return await GetByIdInternalAsync(proxyOrderId, userId, isAdmin, store.BankTransferInstructions, cancellationToken);
    }

    public async Task<ProxyOrderDto> SubmitReceiptAsync(int proxyOrderId, SubmitProxyReceiptDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (string.IsNullOrWhiteSpace(dto.Reference))
            throw new UnprocessableEntityException("شماره پیگیری فیش واریز الزامی است.", ErrorCodes.ValidationError.Code);

        var reference = dto.Reference.Trim();
        var receiptUrl = string.IsNullOrWhiteSpace(dto.ReceiptImageUrl) ? null : dto.ReceiptImageUrl.Trim();
        if (receiptUrl is not null)
            EnsureReceiptUrlAllowed(receiptUrl);

        var userId = _currentUser.GetCurrentUserId();
        var order = await GetOwnedSubmittableAsync(proxyOrderId, userId, cancellationToken);
        var previousUrl = order.BankTransferReceiptUrl;
        var prevStatus = order.Status;
        var now = UtcNow;

        order.BankTransferReceiptReference = reference;
        order.BankTransferReceiptUrl = receiptUrl;
        order.ReceiptSubmittedAtUtc = now;
        order.Status = ProxyOrderStatus.ReceiptSubmitted;
        order.UpdatedAtUtc = now;

        _unitOfWork.Repository<ProxyOrder>().Update(order);
        await AddHistoryAsync(order.ProxyOrderId, prevStatus, order.Status, userId, $"ثبت شماره پیگیری فیش: {reference}", now, cancellationToken);

        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("تغییرات هم‌زمان روی این سفارش رخ داده است.", ErrorCodes.ConcurrencyConflict.Code);
        }

        if (!string.IsNullOrWhiteSpace(previousUrl)
            && previousUrl.StartsWith("private:", StringComparison.Ordinal)
            && !string.Equals(previousUrl, receiptUrl, StringComparison.Ordinal))
        {
            await _storage.DeletePrivateAsync(previousUrl["private:".Length..], CancellationToken.None);
        }

        var store = await _storeSettings.GetSettingsAsync(cancellationToken);
        return await GetByIdInternalAsync(order.ProxyOrderId, userId, isAdmin: false, store.BankTransferInstructions, cancellationToken);
    }

    public async Task<ProxyOrderDto> UploadReceiptAsync(
        int proxyOrderId,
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

        var userId = _currentUser.GetCurrentUserId();
        var order = await GetOwnedSubmittableAsync(proxyOrderId, userId, cancellationToken);
        var previousUrl = order.BankTransferReceiptUrl;
        var prevStatus = order.Status;
        var now = UtcNow;

        var storedKey = await _storage.SavePrivateAsync(content, fileName, contentType, cancellationToken);
        try
        {
            if (!string.IsNullOrWhiteSpace(reference))
                order.BankTransferReceiptReference = reference.Trim();

            order.BankTransferReceiptUrl = $"private:{storedKey}";
            order.ReceiptSubmittedAtUtc = now;
            order.Status = ProxyOrderStatus.ReceiptSubmitted;
            order.UpdatedAtUtc = now;

            _unitOfWork.Repository<ProxyOrder>().Update(order);
            await AddHistoryAsync(order.ProxyOrderId, prevStatus, order.Status, userId, "بارگذاری تصویر فیش واریز", now, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            if (!string.IsNullOrWhiteSpace(previousUrl) && previousUrl.StartsWith("private:", StringComparison.Ordinal))
                await _storage.DeletePrivateAsync(previousUrl["private:".Length..], CancellationToken.None);
        }
        catch
        {
            await _storage.DeletePrivateAsync(storedKey, CancellationToken.None);
            throw;
        }

        var store = await _storeSettings.GetSettingsAsync(cancellationToken);
        return await GetByIdInternalAsync(order.ProxyOrderId, userId, isAdmin: false, store.BankTransferInstructions, cancellationToken);
    }

    public async Task<(Stream Stream, string ContentType, string FileName)> GetReceiptFileAsync(
        int proxyOrderId,
        CancellationToken cancellationToken = default)
    {
        var order = await _unitOfWork.Repository<ProxyOrder>()
            .FirstOrDefaultAsync(new Spec<ProxyOrder>().Where(o => o.ProxyOrderId == proxyOrderId), cancellationToken)
            ?? throw new NotFoundException("سفارش یافت نشد.", ErrorCodes.NotFound.Code);

        var isAdmin = await _currentUser.HasPermissionAsync(PermissionCodes.AdminFull, cancellationToken)
                      || await _currentUser.HasPermissionAsync(PermissionCodes.FinanceRead, cancellationToken);
        if (!isAdmin && order.UserId != _currentUser.TryGetCurrentUserId())
            throw new NotFoundException("سفارش یافت نشد.", ErrorCodes.NotFound.Code);

        if (string.IsNullOrWhiteSpace(order.BankTransferReceiptUrl)
            || !order.BankTransferReceiptUrl.StartsWith("private:", StringComparison.Ordinal))
        {
            throw new NotFoundException("تصویر فیش یافت نشد.", ErrorCodes.NotFound.Code);
        }

        var opened = await _storage.OpenPrivateReadAsync(order.BankTransferReceiptUrl["private:".Length..], cancellationToken);
        return opened ?? throw new NotFoundException("فایل تصویر فیش یافت نشد.", ErrorCodes.NotFound.Code);
    }

    public async Task<ProxyOrderDto> CancelAsync(int proxyOrderId, string? reason, CancellationToken cancellationToken = default)
    {
        var userId = _currentUser.GetCurrentUserId();
        var isAdmin = await _currentUser.HasPermissionAsync(PermissionCodes.AdminFull, cancellationToken);

        var order = await _unitOfWork.Repository<ProxyOrder>()
            .FirstOrDefaultAsync(new Spec<ProxyOrder>().Where(o => o.ProxyOrderId == proxyOrderId).AsTracking(), cancellationToken)
            ?? throw new NotFoundException("سفارش یافت نشد.", ErrorCodes.NotFound.Code);

        if (!isAdmin && order.UserId != userId)
            throw new NotFoundException("سفارش یافت نشد.", ErrorCodes.NotFound.Code);

        if (!isAdmin && order.Status is not (ProxyOrderStatus.AwaitingPayment or ProxyOrderStatus.AdjustmentRequired))
            throw new ConflictException("فقط سفارش‌های در انتظار پرداخت قابل لغو توسط مشتری هستند.", ErrorCodes.ProxyOrderInvalidState.Code);

        if (isAdmin && order.Status is ProxyOrderStatus.Delivered or ProxyOrderStatus.Cancelled or ProxyOrderStatus.Refunded)
            throw new ConflictException("این سفارش در وضعیت فعلی قابل لغو نیست.", ErrorCodes.ProxyOrderInvalidState.Code);

        var prev = order.Status;
        var now = UtcNow;
        order.Status = ProxyOrderStatus.Cancelled;
        order.UpdatedAtUtc = now;
        if (!string.IsNullOrWhiteSpace(reason))
            order.AdminNotes = AppendNote(order.AdminNotes, $"لغو: {reason.Trim()}");

        _unitOfWork.Repository<ProxyOrder>().Update(order);
        await AddHistoryAsync(order.ProxyOrderId, prev, order.Status, userId, reason ?? "لغو سفارش", now, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var store = await _storeSettings.GetSettingsAsync(cancellationToken);
        return await GetByIdInternalAsync(order.ProxyOrderId, userId, isAdmin, store.BankTransferInstructions, cancellationToken);
    }

    // ==================== عملیات ادمین ====================

    public async Task<PagedResult<ProxyOrderDto>> GetAdminOrdersAsync(
        ProxyOrderStatus? status = null,
        string? search = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        (pageNumber, pageSize) = NormalizePage(pageNumber, pageSize);
        var store = await _storeSettings.GetSettingsAsync(cancellationToken);

        var spec = new Spec<ProxyOrder>();
        if (status.HasValue)
            spec.Where(o => o.Status == status.Value);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            spec.Where(o => o.OrderNumber.Contains(term)
                            || o.StoreDomain.Contains(term)
                            || o.ShippingPhoneNumber.Contains(term)
                            || (o.BankTransferReceiptReference != null && o.BankTransferReceiptReference.Contains(term)));
        }

        spec.OrderByDescending(o => o.CreatedAtUtc).ThenByDescending(o => o.ProxyOrderId);

        var repo = _unitOfWork.Repository<ProxyOrder>();
        var total = await repo.CountAsync(spec, cancellationToken);
        var rows = await repo.ListAsync(
            spec.Include(o => o.StatusHistory).ApplyPaging((pageNumber - 1) * pageSize, pageSize),
            cancellationToken);

        return new PagedResult<ProxyOrderDto>
        {
            Items = rows.Select(o => MapOrder(o, store.BankTransferInstructions)).ToList(),
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total
        };
    }

    public async Task<ProxyOrderDto> ConfirmPaymentAsync(int proxyOrderId, ConfirmProxyPaymentDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        var adminId = _currentUser.GetCurrentUserId();

        var order = await _unitOfWork.Repository<ProxyOrder>()
            .FirstOrDefaultAsync(new Spec<ProxyOrder>().Where(o => o.ProxyOrderId == proxyOrderId).AsTracking(), cancellationToken)
            ?? throw new NotFoundException("سفارش یافت نشد.", ErrorCodes.NotFound.Code);

        if (order.Status is not (ProxyOrderStatus.ReceiptSubmitted or ProxyOrderStatus.AwaitingPayment or ProxyOrderStatus.AdjustmentRequired))
            throw new ConflictException("فقط سفارش‌های در انتظار بررسی فیش یا پرداخت قابل تأیید هستند.", ErrorCodes.ProxyOrderInvalidState.Code);

        var received = dto.ReceivedAmountRial.HasValue
            ? RialMoney.Round(dto.ReceivedAmountRial.Value)
            : order.RemainingDueRial;

        if (received <= 0m)
            throw new UnprocessableEntityException("مبلغ دریافتی باید بزرگ‌تر از صفر باشد.", ErrorCodes.ValidationError.Code);

        var prev = order.Status;
        var now = UtcNow;
        order.PaidAmountRial += received;
        order.PaymentConfirmedAtUtc = now;
        order.PaymentConfirmedByUserId = adminId;
        var netPaidAfter = Math.Max(0m, order.PaidAmountRial - order.RefundedAmountRial);
        order.Status = netPaidAfter >= order.EffectivePayableRial
            ? ProxyOrderStatus.PaymentConfirmed
            : ProxyOrderStatus.AdjustmentRequired;
        order.UpdatedAtUtc = now;
        if (!string.IsNullOrWhiteSpace(dto.AdminNote))
            order.AdminNotes = AppendNote(order.AdminNotes, dto.AdminNote.Trim());

        _unitOfWork.Repository<ProxyOrder>().Update(order);
        await AddHistoryAsync(order.ProxyOrderId, prev, order.Status, adminId,
            $"تأیید واریز {received:N0} ریال{(dto.AdminNote is null ? string.Empty : $" — {dto.AdminNote.Trim()}")}",
            now, cancellationToken);

        await _auditService.RecordAsync(
            "ProxyOrder.PaymentConfirmed",
            nameof(ProxyOrder),
            order.ProxyOrderId.ToString(),
            $"number={order.OrderNumber} | received={received} | paidTotal={order.PaidAmountRial} | effective={order.EffectivePayableRial}",
            cancellationToken);

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var store = await _storeSettings.GetSettingsAsync(cancellationToken);
        return await GetByIdInternalAsync(order.ProxyOrderId, adminId, isAdmin: true, store.BankTransferInstructions, cancellationToken);
    }

    public async Task<ProxyOrderDto> RejectReceiptAsync(int proxyOrderId, RejectProxyReceiptDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (string.IsNullOrWhiteSpace(dto.Reason))
            throw new UnprocessableEntityException("دلیل رد فیش الزامی است.", ErrorCodes.ValidationError.Code);

        var adminId = _currentUser.GetCurrentUserId();
        var order = await _unitOfWork.Repository<ProxyOrder>()
            .FirstOrDefaultAsync(new Spec<ProxyOrder>().Where(o => o.ProxyOrderId == proxyOrderId).AsTracking(), cancellationToken)
            ?? throw new NotFoundException("سفارش یافت نشد.", ErrorCodes.NotFound.Code);

        if (order.Status != ProxyOrderStatus.ReceiptSubmitted)
            throw new ConflictException("فقط فیش‌های ثبت‌شده قابل رد کردن هستند.", ErrorCodes.ProxyOrderInvalidState.Code);

        var prev = order.Status;
        var now = UtcNow;
        order.Status = ProxyOrderStatus.AwaitingPayment;
        order.AdjustmentReason = dto.Reason.Trim();
        order.AdminNotes = AppendNote(order.AdminNotes, $"رد فیش: {dto.Reason.Trim()}");
        order.UpdatedAtUtc = now;

        _unitOfWork.Repository<ProxyOrder>().Update(order);
        await AddHistoryAsync(order.ProxyOrderId, prev, order.Status, adminId, $"رد فیش: {dto.Reason.Trim()}", now, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var store = await _storeSettings.GetSettingsAsync(cancellationToken);
        return await GetByIdInternalAsync(order.ProxyOrderId, adminId, isAdmin: true, store.BankTransferInstructions, cancellationToken);
    }

    public async Task<ProxyOrderDto> AdjustQuoteAsync(int proxyOrderId, AdjustProxyQuoteDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (string.IsNullOrWhiteSpace(dto.Reason))
            throw new UnprocessableEntityException("دلیل اصلاح قیمت الزامی است.", ErrorCodes.ValidationError.Code);

        var adminId = _currentUser.GetCurrentUserId();
        var settings = await GetOrInitSettingsAsync(tracking: false, cancellationToken);

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var order = await _unitOfWork.Repository<ProxyOrder>()
                .FirstOrDefaultAsync(new Spec<ProxyOrder>().Where(o => o.ProxyOrderId == proxyOrderId).AsTracking(), cancellationToken)
                ?? throw new NotFoundException("سفارش یافت نشد.", ErrorCodes.NotFound.Code);

            if (order.Status is ProxyOrderStatus.Delivered or ProxyOrderStatus.Cancelled or ProxyOrderStatus.Refunded)
                throw new ConflictException("امکان اصلاح قیمت در این وضعیت وجود ندارد.", ErrorCodes.ProxyOrderInvalidState.Code);

            var unitPrice = dto.UnitForeignPrice ?? order.UnitForeignPrice;
            var rateRial = dto.OverrideRateRial ?? order.LockedRateRial;
            if (unitPrice <= 0m || rateRial <= 0m)
                throw new UnprocessableEntityException("قیمت ارزی و نرخ ارز باید بزرگ‌تر از صفر باشند.", ErrorCodes.ValidationError.Code);

            var itemsRial = RialMoney.Round(unitPrice * order.Quantity * rateRial);
            var serviceFeeRial = dto.ServiceFeeRial.HasValue
                ? RialMoney.Round(Math.Max(0m, dto.ServiceFeeRial.Value))
                : order.ServiceFeeRial;
            var shippingRial = dto.EstimatedShippingRial.HasValue
                ? RialMoney.Round(Math.Max(0m, dto.EstimatedShippingRial.Value))
                : order.EstimatedShippingRial;

            var newTotal = RoundUp(itemsRial + serviceFeeRial + shippingRial, settings.CardToCardRoundingStepRial);
            var prev = order.Status;
            var now = UtcNow;

            order.UnitForeignPrice = unitPrice;
            order.LockedRateRial = RialMoney.Round(rateRial);
            order.ItemsRial = itemsRial;
            order.ServiceFeeRial = serviceFeeRial;
            order.EstimatedShippingRial = shippingRial;
            order.FinalTotalPayableRial = newTotal;
            order.AdjustmentReason = dto.Reason.Trim();
            order.QuoteExpiresAtUtc = now.AddMinutes(settings.QuoteExpiryMinutes);
            order.UpdatedAtUtc = now;

            var netPaid = Math.Max(0m, order.PaidAmountRial - order.RefundedAmountRial);
            if (netPaid > newTotal && dto.CreditOverpaymentToWallet)
            {
                var diff = netPaid - newTotal;
                await _walletService.CreditInTransactionAsync(
                    order.UserId,
                    diff,
                    WalletTransactionType.AdminCredit,
                    deduplicationKey: $"proxy-overpay:{order.ProxyOrderId}:{newTotal}",
                    reference: order.OrderNumber,
                    note: $"بازگشت اضافه‌پرداخت اصلاح قیمت سفارش {order.OrderNumber}",
                    cancellationToken: cancellationToken);
                order.RefundedAmountRial += diff;
            }
            else if (netPaid < newTotal && order.Status != ProxyOrderStatus.AwaitingPayment)
            {
                order.Status = ProxyOrderStatus.AdjustmentRequired;
            }

            _unitOfWork.Repository<ProxyOrder>().Update(order);
            await AddHistoryAsync(order.ProxyOrderId, prev, order.Status, adminId,
                $"اصلاح قیمت به {newTotal:N0} ریال — {dto.Reason.Trim()}", now, cancellationToken);

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);

            var store = await _storeSettings.GetSettingsAsync(cancellationToken);
            return await GetByIdInternalAsync(order.ProxyOrderId, adminId, isAdmin: true, store.BankTransferInstructions, cancellationToken);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<ProxyOrderDto> UpdateStatusAsync(int proxyOrderId, UpdateProxyOrderStatusDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        var adminId = _currentUser.GetCurrentUserId();

        var order = await _unitOfWork.Repository<ProxyOrder>()
            .FirstOrDefaultAsync(new Spec<ProxyOrder>().Where(o => o.ProxyOrderId == proxyOrderId).AsTracking(), cancellationToken)
            ?? throw new NotFoundException("سفارش یافت نشد.", ErrorCodes.NotFound.Code);

        if (dto.Status is ProxyOrderStatus.AwaitingPayment or ProxyOrderStatus.ReceiptSubmitted
            or ProxyOrderStatus.PaymentConfirmed or ProxyOrderStatus.Refunded)
        {
            throw new ConflictException("برای تغییر به این وضعیت از مسیر اختصاصی آن استفاده کنید.", ErrorCodes.ProxyOrderInvalidState.Code);
        }

        if (dto.Status is ProxyOrderStatus.Purchasing or ProxyOrderStatus.PurchasedFromSource
                or ProxyOrderStatus.InTransitToIran or ProxyOrderStatus.ArrivedInIran
                or ProxyOrderStatus.ShippedDomestic or ProxyOrderStatus.Delivered
            && Math.Max(0m, order.PaidAmountRial - order.RefundedAmountRial) < order.EffectivePayableRial)
        {
            throw new ConflictException("پیش از خرید یا ارسال، باید کل مبلغ سفارش تأیید شده باشد.", ErrorCodes.ProxyOrderInvalidState.Code);
        }

        var prev = order.Status;
        var now = UtcNow;
        order.Status = dto.Status;
        order.SourceOrderReference = NormalizeOptional(dto.SourceOrderReference, 120) ?? order.SourceOrderReference;
        order.ActualForeignCost = dto.ActualForeignCost ?? order.ActualForeignCost;
        order.InternationalTrackingCode = NormalizeOptional(dto.InternationalTrackingCode, 120) ?? order.InternationalTrackingCode;
        order.DomesticCarrier = NormalizeOptional(dto.DomesticCarrier, 100) ?? order.DomesticCarrier;
        order.DomesticTrackingCode = NormalizeOptional(dto.DomesticTrackingCode, 120) ?? order.DomesticTrackingCode;
        if (!string.IsNullOrWhiteSpace(dto.Note))
            order.AdminNotes = AppendNote(order.AdminNotes, dto.Note.Trim());
        order.UpdatedAtUtc = now;

        _unitOfWork.Repository<ProxyOrder>().Update(order);
        await AddHistoryAsync(order.ProxyOrderId, prev, order.Status, adminId, dto.Note ?? $"تغییر وضعیت به {dto.Status}", now, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var store = await _storeSettings.GetSettingsAsync(cancellationToken);
        return await GetByIdInternalAsync(order.ProxyOrderId, adminId, isAdmin: true, store.BankTransferInstructions, cancellationToken);
    }

    public async Task<ProxyOrderDto> RefundAsync(int proxyOrderId, RefundProxyOrderDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        var adminId = _currentUser.GetCurrentUserId();

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var order = await _unitOfWork.Repository<ProxyOrder>()
                .FirstOrDefaultAsync(new Spec<ProxyOrder>().Where(o => o.ProxyOrderId == proxyOrderId).AsTracking(), cancellationToken)
                ?? throw new NotFoundException("سفارش یافت نشد.", ErrorCodes.NotFound.Code);

            var refundable = Math.Max(0m, order.PaidAmountRial - order.RefundedAmountRial);
            if (refundable <= 0m)
                throw new ConflictException("مبلغی برای بازگشت وجه روی این سفارش باقی نمانده است.", ErrorCodes.ProxyOrderInvalidState.Code);

            var refundAmount = dto.AmountRial.HasValue ? RialMoney.Round(dto.AmountRial.Value) : refundable;
            if (refundAmount <= 0m || refundAmount > refundable)
                throw new UnprocessableEntityException("مبلغ بازگشت وجه نامعتبر است.", ErrorCodes.ValidationError.Code);

            if (!dto.RefundToWallet && string.IsNullOrWhiteSpace(dto.BankReference))
                throw new UnprocessableEntityException("برای بازگشت بانکی، شماره پیگیری الزامی است.", ErrorCodes.ValidationError.Code);

            var now = UtcNow;
            var prev = order.Status;

            if (dto.RefundToWallet)
            {
                await _walletService.CreditInTransactionAsync(
                    order.UserId,
                    refundAmount,
                    WalletTransactionType.ReturnRefund,
                    deduplicationKey: $"proxy-refund:{order.ProxyOrderId}:{order.RefundedAmountRial + refundAmount}",
                    reference: order.OrderNumber,
                    note: $"بازگشت وجه سفارش خرید خارجی {order.OrderNumber}",
                    cancellationToken: cancellationToken);
                order.RefundReference = $"WALLET:{order.OrderNumber}";
            }
            else
            {
                order.RefundReference = dto.BankReference!.Trim();
            }

            order.RefundedAmountRial += refundAmount;
            if (order.RefundedAmountRial >= order.PaidAmountRial)
                order.Status = ProxyOrderStatus.Refunded;
            order.UpdatedAtUtc = now;

            _unitOfWork.Repository<ProxyOrder>().Update(order);
            await AddHistoryAsync(order.ProxyOrderId, prev, order.Status, adminId,
                $"بازگشت وجه {refundAmount:N0} ریال ({(dto.RefundToWallet ? "کیف پول" : order.RefundReference)})", now, cancellationToken);

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);

            var store = await _storeSettings.GetSettingsAsync(cancellationToken);
            return await GetByIdInternalAsync(order.ProxyOrderId, adminId, isAdmin: true, store.BankTransferInstructions, cancellationToken);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    // ==================== ابزارها ====================

    private async Task EnsureEnabledAsync(CancellationToken cancellationToken)
    {
        var store = await _storeSettings.GetSettingsAsync(cancellationToken);
        if (!store.EnableProxyOrders)
            throw new ConflictException(ErrorCodes.ProxyOrdersDisabled.Message, ErrorCodes.ProxyOrdersDisabled.Code);
    }

    private async Task<ProxyOrderSettings> GetOrInitSettingsAsync(bool tracking, CancellationToken cancellationToken)
    {
        var spec = new Spec<ProxyOrderSettings>().Where(s => s.Id == ProxyOrderSettings.SingletonId);
        if (tracking)
            spec.AsTracking();

        var existing = await _unitOfWork.Repository<ProxyOrderSettings>().FirstOrDefaultAsync(spec, cancellationToken);
        if (existing is not null)
            return existing;

        var created = new ProxyOrderSettings
        {
            Id = ProxyOrderSettings.SingletonId,
            UpdatedAtUtc = UtcNow
        };
        try
        {
            await _unitOfWork.Repository<ProxyOrderSettings>().AddAsync(created, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return created;
        }
        catch (DbUpdateException)
        {
            var reload = new Spec<ProxyOrderSettings>().Where(s => s.Id == ProxyOrderSettings.SingletonId);
            if (tracking) reload.AsTracking();
            return await _unitOfWork.Repository<ProxyOrderSettings>().FirstOrDefaultAsync(reload, cancellationToken)
                ?? throw new InvalidOperationException("Failed to initialize ProxyOrderSettings.");
        }
    }

    private async Task<ProxyOrder> GetOwnedSubmittableAsync(int proxyOrderId, int userId, CancellationToken cancellationToken)
    {
        var order = await _unitOfWork.Repository<ProxyOrder>()
            .FirstOrDefaultAsync(new Spec<ProxyOrder>().Where(o => o.ProxyOrderId == proxyOrderId).AsTracking(), cancellationToken);

        if (order is null || order.UserId != userId)
            throw new NotFoundException("سفارش یافت نشد.", ErrorCodes.NotFound.Code);

        if (order.Status is not (ProxyOrderStatus.AwaitingPayment or ProxyOrderStatus.AdjustmentRequired or ProxyOrderStatus.ReceiptSubmitted))
            throw new ConflictException("ثبت فیش در این وضعیت مجاز نیست.", ErrorCodes.ProxyOrderInvalidState.Code);

        return order;
    }

    private async Task<ProxyOrderDto> GetByIdInternalAsync(
        int proxyOrderId, int userId, bool isAdmin, string? bankInstructions, CancellationToken cancellationToken)
    {
        var order = await _unitOfWork.Repository<ProxyOrder>()
            .FirstOrDefaultAsync(new Spec<ProxyOrder>()
                .Where(o => o.ProxyOrderId == proxyOrderId)
                .Include(o => o.StatusHistory), cancellationToken)
            ?? throw new NotFoundException("سفارش یافت نشد.", ErrorCodes.NotFound.Code);

        if (!isAdmin && order.UserId != userId)
            throw new NotFoundException("سفارش یافت نشد.", ErrorCodes.NotFound.Code);

        return MapOrder(order, bankInstructions);
    }

    private async Task<(string FullName, string Address, string Phone, string? Province, string? City, string? PostalCode)>
        ResolveShippingSnapshotAsync(int userId, CreateProxyOrderDto dto, CancellationToken cancellationToken)
    {
        if (dto.AddressId.HasValue)
        {
            var address = await _unitOfWork.Repository<Address>()
                .FirstOrDefaultAsync(
                    new Spec<Address>().Where(a => a.AddressId == dto.AddressId.Value && a.UserId == userId)
                        .Include(a => a.City),
                    cancellationToken)
                ?? throw new NotFoundException("نشانی انتخاب‌شده یافت نشد.", ErrorCodes.NotFound.Code);

            var phoneSource = !string.IsNullOrWhiteSpace(dto.ShippingPhoneNumber)
                ? dto.ShippingPhoneNumber
                : (await _unitOfWork.Repository<User>().GetByIdAsync(userId, cancellationToken))?.PhoneNumber ?? string.Empty;

            var normalizedPhone = IranianPhoneNumber.NormalizeOrThrow(phoneSource);
            var fullAddress = $"{address.StreetAddress} پلاک {address.Plaque} واحد {address.Unit}".Trim();
            return ($"{address.RecipientFirstName} {address.RecipientLastName}".Trim(),
                fullAddress, normalizedPhone, null, address.City?.CityName, address.PostalCode);
        }

        if (string.IsNullOrWhiteSpace(dto.ShippingFullName)
            || string.IsNullOrWhiteSpace(dto.ShippingAddress)
            || string.IsNullOrWhiteSpace(dto.ShippingPhoneNumber))
        {
            throw new UnprocessableEntityException("نام گیرنده، نشانی و شماره موبایل الزامی است.", ErrorCodes.ValidationError.Code);
        }

        return (dto.ShippingFullName.Trim(),
            dto.ShippingAddress.Trim(),
            IranianPhoneNumber.NormalizeOrThrow(dto.ShippingPhoneNumber),
            NormalizeOptional(dto.ShippingProvince, 100),
            NormalizeOptional(dto.ShippingCity, 100),
            NormalizeOptional(dto.ShippingPostalCode, 20));
    }

    private static ProxyQuoteDto BuildQuote(
        decimal unitForeignPrice,
        int quantity,
        int estimatedWeightGrams,
        string currency,
        BusinessLogic.DTOs.ExchangeRate.ExchangeRateDto rate,
        ProxyOrderSettings settings,
        DateTime nowUtc)
    {
        if (unitForeignPrice <= 0m)
            throw new UnprocessableEntityException("قیمت ارزی باید بزرگ‌تر از صفر باشد.", ErrorCodes.ValidationError.Code);

        var safeQty = Math.Clamp(quantity <= 0 ? 1 : quantity, 1, 50);
        var safeWeight = Math.Clamp(estimatedWeightGrams <= 0 ? 500 : estimatedWeightGrams, 50, 50_000);
        var foreignTotal = unitForeignPrice * safeQty;
        var itemsRial = RialMoney.Round(foreignTotal * rate.EffectiveRateRial);
        var feeByPercent = RialMoney.Round(itemsRial * settings.DefaultServiceFeePercent / 100m);
        var serviceFeeRial = Math.Max(settings.MinServiceFeeRial, feeByPercent);
        var billableKg = Math.Ceiling(safeWeight * safeQty / 1000m);
        var shippingRial = settings.EstimatedShippingBaseRial
                           + RialMoney.Round(billableKg * settings.InternationalShippingPerKgRial);
        var rawTotal = itemsRial + serviceFeeRial + shippingRial;
        var totalPayable = RoundUp(rawTotal, settings.CardToCardRoundingStepRial);

        return new ProxyQuoteDto
        {
            CurrencyCode = currency,
            UnitForeignPrice = unitForeignPrice,
            Quantity = safeQty,
            ForeignTotal = foreignTotal,
            EstimatedWeightGrams = safeWeight * safeQty,
            EffectiveRateRial = rate.EffectiveRateRial,
            RateSource = rate.IsManualOverrideActive ? "ManualOverride" : rate.Source,
            RateIsStale = rate.IsStale,
            ItemsRial = itemsRial,
            ServiceFeePercent = settings.DefaultServiceFeePercent,
            ServiceFeeRial = serviceFeeRial,
            EstimatedShippingRial = shippingRial,
            RawTotalRial = rawTotal,
            TotalPayableRial = totalPayable,
            QuotedAtUtc = nowUtc,
            QuoteExpiresAtUtc = nowUtc.AddMinutes(Math.Max(5, settings.QuoteExpiryMinutes))
        };
    }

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
        {
            throw new UnprocessableEntityException("نشانی تصویر فیش معتبر نیست.", ErrorCodes.ValidationError.Code);
        }

        if (_urlOptions.AllowedExternalHosts is { Length: > 0 })
        {
            var allowed = _urlOptions.AllowedExternalHosts
                .Where(ProductImageUrlOptions.IsValidHost)
                .Select(h => new Uri("https://" + h).IdnHost);
            if (!allowed.Contains(uri.IdnHost, StringComparer.OrdinalIgnoreCase))
                throw new UnprocessableEntityException("میزبان تصویر فیش در فهرست مجاز نیست.", "IMAGE_HOST_NOT_ALLOWED");
        }
    }

    private static string EnsureCurrencyAllowed(string currencyCode, ProxyOrderSettings settings)
    {
        var normalized = (currencyCode ?? string.Empty).Trim().ToUpperInvariant();
        var allowed = SplitCsv(settings.AllowedCurrenciesCsv).Select(c => c.ToUpperInvariant()).ToHashSet();
        if (!allowed.Contains(normalized))
            throw new UnprocessableEntityException($"ارز «{normalized}» پشتیبانی نمی‌شود.", ErrorCodes.ExchangeRateInvalid.Code);
        return normalized;
    }

    private static void EnsureDomainAllowed(string domain, ProxyOrderSettings settings)
    {
        var allowed = SplitCsv(settings.AllowedDomainsCsv).Select(d => d.ToLowerInvariant()).ToList();
        if (allowed.Count == 0)
            return;

        if (!allowed.Any(a => domain == a || domain.EndsWith("." + a, StringComparison.OrdinalIgnoreCase)))
            throw new UnprocessableEntityException(ErrorCodes.ProxyDomainNotAllowed.Message, ErrorCodes.ProxyDomainNotAllowed.Code);
    }

    private async Task AddHistoryAsync(
        int proxyOrderId, ProxyOrderStatus from, ProxyOrderStatus to, int? userId, string? note, DateTime now, CancellationToken ct)
    {
        await _unitOfWork.Repository<ProxyOrderStatusHistory>().AddAsync(new ProxyOrderStatusHistory
        {
            ProxyOrderId = proxyOrderId,
            FromStatus = from,
            ToStatus = to,
            ChangedByUserId = userId,
            Note = note is { Length: > 480 } ? note[..480] : note,
            ChangedAtUtc = now
        }, ct);
    }

    private static ProxyOrderDto MapOrder(ProxyOrder o, string? bankInstructions) => new()
    {
        ProxyOrderId = o.ProxyOrderId,
        OrderNumber = o.OrderNumber,
        UserId = o.UserId,
        Status = o.Status,
        ProductUrl = o.ProductUrl,
        StoreDomain = o.StoreDomain,
        ProductTitle = o.ProductTitle,
        ProductImageUrl = o.ProductImageUrl,
        SelectedSize = o.SelectedSize,
        SelectedColor = o.SelectedColor,
        CustomerNotes = o.CustomerNotes,
        Quantity = o.Quantity,
        EstimatedWeightGrams = o.EstimatedWeightGrams,
        CurrencyCode = o.CurrencyCode,
        UnitForeignPrice = o.UnitForeignPrice,
        LockedRateRial = o.LockedRateRial,
        RateSource = o.RateSource,
        RateLockedAtUtc = o.RateLockedAtUtc,
        QuoteExpiresAtUtc = o.QuoteExpiresAtUtc,
        ItemsRial = o.ItemsRial,
        ServiceFeeRial = o.ServiceFeeRial,
        EstimatedShippingRial = o.EstimatedShippingRial,
        TotalPayableRial = o.TotalPayableRial,
        FinalTotalPayableRial = o.FinalTotalPayableRial,
        EffectivePayableRial = o.EffectivePayableRial,
        AdjustmentReason = o.AdjustmentReason,
        PaidAmountRial = o.PaidAmountRial,
        RemainingDueRial = o.RemainingDueRial,
        RefundedAmountRial = o.RefundedAmountRial,
        BankTransferReceiptReference = o.BankTransferReceiptReference,
        BankTransferReceiptUrl = o.BankTransferReceiptUrl is { } url && url.StartsWith("private:", StringComparison.Ordinal)
            ? $"/api/v1/proxy-orders/{o.ProxyOrderId}/receipt/file"
            : o.BankTransferReceiptUrl,
        ReceiptSubmittedAtUtc = o.ReceiptSubmittedAtUtc,
        PaymentConfirmedAtUtc = o.PaymentConfirmedAtUtc,
        BankTransferInstructions = bankInstructions,
        ShippingFullName = o.ShippingFullName,
        ShippingAddress = o.ShippingAddress,
        ShippingPhoneNumber = o.ShippingPhoneNumber,
        ShippingProvince = o.ShippingProvince,
        ShippingCity = o.ShippingCity,
        ShippingPostalCode = o.ShippingPostalCode,
        SourceOrderReference = o.SourceOrderReference,
        ActualForeignCost = o.ActualForeignCost,
        InternationalTrackingCode = o.InternationalTrackingCode,
        DomesticCarrier = o.DomesticCarrier,
        DomesticTrackingCode = o.DomesticTrackingCode,
        RefundReference = o.RefundReference,
        AdminNotes = o.AdminNotes,
        CreatedAtUtc = o.CreatedAtUtc,
        UpdatedAtUtc = o.UpdatedAtUtc,
        History = o.StatusHistory.OrderBy(h => h.ChangedAtUtc).ThenBy(h => h.ProxyOrderStatusHistoryId)
            .Select(h => new ProxyOrderStatusHistoryDto
            {
                FromStatus = h.FromStatus,
                ToStatus = h.ToStatus,
                Note = h.Note,
                ChangedAtUtc = h.ChangedAtUtc
            }).ToList()
    };

    private static ProxyOrderSettingsDto MapSettings(ProxyOrderSettings s) => new()
    {
        AllowedCurrenciesCsv = s.AllowedCurrenciesCsv,
        DefaultServiceFeePercent = s.DefaultServiceFeePercent,
        MinServiceFeeRial = s.MinServiceFeeRial,
        EstimatedShippingBaseRial = s.EstimatedShippingBaseRial,
        InternationalShippingPerKgRial = s.InternationalShippingPerKgRial,
        CardToCardRoundingStepRial = s.CardToCardRoundingStepRial,
        QuoteExpiryMinutes = s.QuoteExpiryMinutes,
        EnableUrlPriceDetection = s.EnableUrlPriceDetection,
        AllowedDomainsCsv = s.AllowedDomainsCsv,
        EstimatedDeliveryDaysMin = s.EstimatedDeliveryDaysMin,
        EstimatedDeliveryDaysMax = s.EstimatedDeliveryDaysMax,
        TermsAndDisclaimer = s.TermsAndDisclaimer,
        UpdatedAtUtc = s.UpdatedAtUtc
    };

    private static decimal RoundUp(decimal amount, decimal step)
    {
        var safeStep = step > 0m ? step : 1m;
        return Math.Ceiling(amount / safeStep) * safeStep;
    }

    private static IEnumerable<string> SplitCsv(string? csv)
        => string.IsNullOrWhiteSpace(csv)
            ? Enumerable.Empty<string>()
            : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string? NormalizeOptional(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length > maxLen ? trimmed[..maxLen] : trimmed;
    }

    private static string? NormalizeSafeImageUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var trimmed = url.Trim();
        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
               && trimmed.Length <= 1000
            ? trimmed
            : null;
    }

    private static string AppendNote(string? existing, string addition)
    {
        var combined = string.IsNullOrWhiteSpace(existing) ? addition : $"{existing} | {addition}";
        return combined.Length > 1000 ? combined[^1000..] : combined;
    }

    private static (int PageNumber, int PageSize) NormalizePage(int pageNumber, int pageSize)
        => (Math.Max(1, pageNumber), Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, 100));
}