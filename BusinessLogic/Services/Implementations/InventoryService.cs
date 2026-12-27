using Application.Common.Constants;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using Application.Options;
using AutoMapper;
using BusinessLogic.DTOs.Listing;
using BusinessLogic.Services.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// پیاده‌سازی موجودی روی موجودیت Inventory (کلید: ListingId + WarehouseId).
/// Phase 2 (D1): موجودی به پیشنهاد فروش (SellerProduct) تعلق دارد، نه به محصول.
/// سیاست Phase 0: تخصیص Greedy از بزرگ‌ترین انبار. منطق پیشرفته (نزدیک‌ترین انبار، FEFO) به فاز ۴ موکول شده است.
/// </summary>
public sealed class InventoryService : IInventoryService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<InventoryService> _logger;
    private readonly InventorySettings _settings;
    private readonly ICurrentUserService _currentUser;
    private readonly IMapper _mapper;
    private readonly INotificationOutboxService? _outbox;
    private readonly ICacheService? _cacheService;

    public InventoryService(
        IUnitOfWork unitOfWork,
        IOptions<InventorySettings> settings,
        ICurrentUserService currentUser,
        IMapper mapper,
        ILogger<InventoryService> logger,
        INotificationOutboxService? outbox = null,
        ICacheService? cacheService = null)
    {
        _unitOfWork = unitOfWork;
        _settings = settings.Value;
        _currentUser = currentUser;
        _mapper = mapper;
        _logger = logger;
        _outbox = outbox;
        _cacheService = cacheService;
    }

    public InventoryService(
        IUnitOfWork unitOfWork,
        IOptions<InventorySettings> settings,
        ICurrentUserService currentUser,
        ILogger<InventoryService> logger)
        : this(unitOfWork, settings, currentUser, null!, logger)
    {
    }

    public async Task<decimal> GetAvailableAsync(int listingId, CancellationToken cancellationToken = default)
    {
        var rows = await GetActiveRowsAsync(listingId, cancellationToken);
        return rows.Sum(r => r.Quantity);
    }

    public async Task ReserveAsync(int listingId, decimal quantity, CancellationToken cancellationToken = default)
    {
        if (quantity <= 0)
            throw new BusinessException("مقدار درخواستی باید بزرگ‌تر از صفر باشد.", "INVALID_QUANTITY");

        // Batch 45c: همان قاعدهٔ مقدار سبد و سفارش (کالای عددی فقط عدد صحیح، بقیه حداکثر دو رقم اعشار).
        await ListingQuantityRule.EnsureValidAsync(_unitOfWork, listingId, quantity, cancellationToken);

        var rows = await GetActiveRowsAsync(listingId, cancellationToken);

        // تصمیم ناظر (گزینهٔ C): در بازهٔ مهاجرت، محصول بدون هیچ ردیف موجودی «نامحدود» تلقی می‌شود.
        if (rows.Count == 0 && !_settings.EnforceStock)
        {
            _logger.LogWarning(
                "Stock enforcement disabled and listing {ListingId} has no inventory rows; treating as unlimited.",
                listingId);
            return;
        }

        var available = rows.Sum(r => r.Quantity);

        if (available < quantity)
        {
            _logger.LogWarning(
                "Insufficient stock for listing {ListingId}. Requested={Requested}, Available={Available}",
                listingId, quantity, available);
            // Batch 7b: کمبود موجودی تعارض وضعیت است (409)، هم‌سو با Inventory.Reserve در دامنه.
            throw new ConflictException("موجودی کافی نیست.", "INSUFFICIENT_STOCK");
        }

        var remaining = quantity;
        foreach (var row in rows.OrderByDescending(r => r.Quantity))
        {
            if (remaining <= 0)
                break;

            var take = Math.Min(row.Quantity, remaining);
            if (take <= 0)
                continue;

            row.Decrease(take);
            remaining -= take;
        }
    }

    public async Task ReleaseAsync(int listingId, decimal quantity, CancellationToken cancellationToken = default)
    {
        if (quantity <= 0)
            return;

        // Batch 43c: قاعدهٔ مقدار (Batch 45c) فقط برای رزرو است. آزادسازی همان مقداری را برمی‌گرداند که قبلاً رزرو شده
        // (شاید پیش از 45c، مثلاً ۰٫۵ کالای عددی) و هرگز نباید جلوی لغو یا برگرداندن سفارش را بگیرد.
        var rows = await GetActiveRowsAsync(listingId, cancellationToken);

        if (rows.Count == 0)
        {
            // محدودیت شناخته‌شده: بدون دفتر رزرو، انبار دقیقِ کسر‌شده قابل بازسازی نیست.
            _logger.LogWarning(
                "Release requested for listing {ListingId} but no active inventory row exists. Quantity={Quantity} was not restored.",
                listingId, quantity);
            return;
        }

        // بازگرداندن به بزرگ‌ترین انبار — مجموع موجودی درست بازمی‌گردد، هرچند توزیع بین انبارها تقریبی است.
        var target = rows.OrderByDescending(r => r.Quantity).First();
        target.Increase(quantity);
    }

    // ==================== Phase 10 (R49) — نوشتن موجودی ====================

    /// <summary>
    /// افزودن موجودی به یک Listing.
    ///
    /// سه تصمیم که هر کدام یک دام واقعی را می‌بندد:
    ///
    /// 1) مالکیت: بدون این بررسی، هر فروشنده‌ای می‌توانست موجودی رقیبش را
    ///    بالا ببرد یا صفر کند. «فروشنده فقط Listing خودش» تنها با policy
    ///    قابل بیان نیست (policy نمی‌داند این Listing مال کیست)، پس اینجا
    ///    اعمال می‌شود.
    /// 2) انبار اختیاری: فروشندهٔ تازه هیچ انباری ندارد و ساخت انبار خودش
    ///    یک فرآیند چندمرحله‌ای است. بدون پیش‌فرض، R49 دوباره ساخته می‌شد.
    ///    (Batch 49: پیش‌فرض، انبار پلتفرمِ موجود است و دیگر ساخته نمی‌شود؛
    ///    انبار صریح باید مال فروشندهٔ Listing یا انبار پلتفرم باشد.)
    /// 3) حالت سخت‌گیرانه: موجودی باید مثبت باشد؛ «افزودن صفر» بی‌معناست
    ///    و «افزودن منفی» باید از مسیر موجودی‌سنجی رد شود، نه اینجا.
    /// </summary>
    public async Task<InventoryStockDto> AddStockAsync(
        int listingId,
        int? warehouseId,
        decimal quantity,
        CancellationToken cancellationToken = default)
    {
        if (quantity <= 0)
            throw new BusinessException("مقدار افزوده باید بزرگ‌تر از صفر باشد.", "INVALID_QUANTITY");

        // Batch 91 (BE-09): کالای عددی فقط مقدار صحیح می‌پذیرد (هم‌سو با Batch 45c).
        await ListingQuantityRule.EnsureValidAsync(_unitOfWork, listingId, quantity, cancellationToken);

        var listing = await _unitOfWork.Repository<SellerProduct>()
            .GetByIdAsync(listingId, cancellationToken)
            ?? throw new NotFoundException("پیشنهاد فروش یافت نشد.", "LISTING_NOT_FOUND");

        await EnsureCanManageListingAsync(listing, cancellationToken);

        var targetWarehouseId = warehouseId ?? await ResolveDefaultWarehouseIdAsync(cancellationToken);

        var warehouse = await _unitOfWork.Repository<Warehouse>()
            .GetByIdAsync(targetWarehouseId, cancellationToken)
            ?? throw new NotFoundException("انبار یافت نشد.", "WAREHOUSE_NOT_FOUND");

        EnsureWarehouseUsableForListing(warehouse, listing);

        var previousAvailable = await GetAvailableAsync(listingId, cancellationToken);

        var row = await _unitOfWork.Repository<Inventory>()
            .FirstOrDefaultAsync(
                new Spec<Inventory>()
                    .Where(i => i.ListingId == listingId && i.WarehouseId == targetWarehouseId)
                    .AsTracking(),
                cancellationToken);

        if (row is null)
        {
            row = new Inventory(listingId, warehouse.WarehouseId, quantity);
            await _unitOfWork.Repository<Inventory>().AddAsync(row, cancellationToken);

            _logger.LogInformation(
                "Inventory created for listing {ListingId} in warehouse {WarehouseId} with {Quantity}.",
                listingId, warehouse.WarehouseId, quantity);
        }
        else
        {
            // ردیفی که با IsActive=false خاموش شده باید دوباره روشن شود؛
            // وگرنه موجودی ثبت می‌شود ولی GetAvailable آن را نمی‌بیند.
            if (!row.IsActive)
                row.IsActive = true;

            row.Increase(quantity);
            _unitOfWork.Repository<Inventory>().Update(row);

            _logger.LogInformation(
                "Inventory increased for listing {ListingId} in warehouse {WarehouseId} by {Quantity}.",
                listingId, warehouse.WarehouseId, quantity);
        }

        // Phase 16 (Batch 98): اگر موجودی از صفر به مثبت برگشت، اعلان‌های «موجود شد خبرم کن» در همان SaveChanges ثبت می‌شوند.
        if (previousAvailable <= 0m && quantity > 0m && _outbox is not null)
            await _outbox.EnqueueStockAvailableForVariantAsync(listing.VariantId, cancellationToken);

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await InvalidateVariantProductCacheAsync(listing.VariantId, cancellationToken);

        if (_mapper != null)
        {
            var dto = _mapper.Map<InventoryStockDto>(row);
            dto.AddedQuantity = quantity;
            dto.AvailableQuantity = await GetAvailableAsync(listingId, cancellationToken);
            return dto;
        }

        return new InventoryStockDto
        {
            ListingId = listingId,
            WarehouseId = warehouse.WarehouseId,
            AddedQuantity = quantity,
            AvailableQuantity = await GetAvailableAsync(listingId, cancellationToken)
        };
    }

    /// <summary>
    /// M7.2 — ایجاد رکورد موجودی برای یک Listing در یک انبار مشخص.
    /// این متد برای تخصیص اولیه موجودی استفاده می‌شود.
    /// </summary>
    public async Task<InventoryStockDto> CreateInventoryAsync(
        int listingId,
        int warehouseId,
        decimal initialQuantity,
        CancellationToken cancellationToken = default)
    {
        if (initialQuantity < 0)
            throw new BusinessException("مقدار اولیه نمی‌تواند منفی باشد.", "INVALID_QUANTITY");

        // Batch 91 (BE-09): برای موجودی اولیهٔ مثبت نیز قاعدهٔ واحد کالا اعمال می‌شود.
        if (initialQuantity > 0)
            await ListingQuantityRule.EnsureValidAsync(_unitOfWork, listingId, initialQuantity, cancellationToken);

        var listing = await _unitOfWork.Repository<SellerProduct>()
            .GetByIdAsync(listingId, cancellationToken)
            ?? throw new NotFoundException("پیشنهاد فروش یافت نشد.", "LISTING_NOT_FOUND");

        await EnsureCanManageListingAsync(listing, cancellationToken);

        var warehouse = await _unitOfWork.Repository<Warehouse>()
            .GetByIdAsync(warehouseId, cancellationToken)
            ?? throw new NotFoundException("انبار یافت نشد.", "WAREHOUSE_NOT_FOUND");

        EnsureWarehouseUsableForListing(warehouse, listing);

        var row = await _unitOfWork.Repository<Inventory>()
            .FirstOrDefaultAsync(
                new Spec<Inventory>()
                    .Where(i => i.ListingId == listingId && i.WarehouseId == warehouseId)
                    .AsTracking(),
                cancellationToken);

        if (row is not null)
            throw new ConflictException("موجودی برای این Listing در این انبار از قبل وجود دارد.", "INVENTORY_ALREADY_EXISTS");

        var newRow = new Inventory(listingId, warehouseId, initialQuantity);
        await _unitOfWork.Repository<Inventory>().AddAsync(newRow, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await InvalidateVariantProductCacheAsync(listing.VariantId, cancellationToken);

        _logger.LogInformation(
            "Inventory created for listing {ListingId} in warehouse {WarehouseId} with initial quantity {Quantity}.",
            listingId, warehouseId, initialQuantity);

        if (_mapper != null)
        {
            var dto = _mapper.Map<InventoryStockDto>(newRow);
            dto.AddedQuantity = initialQuantity;
            dto.AvailableQuantity = await GetAvailableAsync(listingId, cancellationToken);
            return dto;
        }

        return new InventoryStockDto
        {
            ListingId = listingId,
            WarehouseId = warehouseId,
            AddedQuantity = initialQuantity,
            AvailableQuantity = await GetAvailableAsync(listingId, cancellationToken)
        };
    }

    /// <summary>فروشندهٔ مالک، یا یک نقش مدیریتی.</summary>
    private async Task EnsureCanManageListingAsync(SellerProduct listing, CancellationToken cancellationToken)
    {
        var userId = _currentUser.TryGetCurrentUserId()
            ?? throw new UnauthorizedException("برای ثبت موجودی باید وارد شوید.", "UNAUTHENTICATED");

        var seller = await _unitOfWork.Repository<Seller>()
            .FirstOrDefaultAsync(
                new Spec<Seller>().Where(s => s.UserId == userId),
                cancellationToken);

        if (seller is not null)
        {
            if (listing.SellerId != seller.SellerId)
                throw new ForbiddenException(
                    "این پیشنهاد فروش به شما تعلق ندارد.", "LISTING_NOT_OWNED");

            if (seller.Status != SellerStatus.Approved || !seller.IsActive)
                throw new ForbiddenException(
                    "فروشنده تأیید نشده نمی‌تواند موجودی ثبت کند.", "SELLER_NOT_APPROVED");

            return;
        }

        // Batch 57 (F-21): دسترسی مدیریتی با مجوز seller.manage، نه نام نقش.
        if (await _currentUser.HasPermissionAsync(PermissionCodes.SellerManage, cancellationToken))
            return;

        // Phase 16 (Batch 94): در پیشنهاد فروش رسمی فروشگاه (IsStoreDefault)، دارندهٔ مجوز catalog.products.write هم مجاز است.
        if (await _currentUser.HasPermissionAsync(PermissionCodes.CatalogProductsWrite, cancellationToken))
        {
            var listingSeller = await _unitOfWork.Repository<Seller>().GetByIdAsync(listing.SellerId, cancellationToken);
            if (listingSeller?.IsStoreDefault == true)
                return;
        }

        throw new ForbiddenException(
            "برای ثبت موجودی این پیشنهاد فروش دسترسی ندارید.", "FORBIDDEN");
    }

    /// <summary>
    /// Batch 49 (F-29): موجودی یک Listing فقط در انبار فروشندهٔ همان Listing یا در انبار
    /// پلتفرم (SellerId == null) ثبت می‌شود — برای مدیر هم. موجودیِ نشسته در انبار
    /// فروشندهٔ دیگر، کالایی است که فروشندهٔ Listing اصلاً در اختیار ندارد.
    /// </summary>
    private static void EnsureWarehouseUsableForListing(Warehouse warehouse, SellerProduct listing)
    {
        if (warehouse.SellerId is not null && warehouse.SellerId != listing.SellerId)
            throw new ForbiddenException(
                "این انبار متعلق به فروشندهٔ این پیشنهاد فروش نیست.", "WAREHOUSE_FORBIDDEN");
    }

    /// <summary>
    /// انبار پیش‌فرض پلتفرم (SellerId == null)، از داده‌ای که از قبل وجود دارد.
    ///
    /// Batch 49 (F-29): پیش‌تر اگر انبار پلتفرم نبود، استان/شهر/آدرس «Platform» به‌صورت ضمنی
    /// ساخته می‌شد و در فهرست عمومی استان‌ها و شهرها پیدا می‌شد. Batch 49b: انبار پلتفرم هنگام راه‌اندازی
    /// از پیکربندی PlatformWarehouse:* ساخته می‌شود (PlatformWarehouseBootstrapper، docs/deployment.md §8)؛
    /// پاسخ 409 فقط تور ایمنی است و در کارکرد عادی نباید دیده شود.
    /// </summary>
    private async Task<int> ResolveDefaultWarehouseIdAsync(CancellationToken cancellationToken)
    {
        var warehouse = await _unitOfWork.Repository<Warehouse>()
            .FirstOrDefaultAsync(
                new Spec<Warehouse>()
                    .Where(w => w.SellerId == null)
                    .OrderBy(w => w.WarehouseId),
                cancellationToken);

        if (warehouse is not null)
            return warehouse.WarehouseId;

        _logger.LogWarning(
            "No platform warehouse is configured; stock without an explicit warehouse cannot be recorded.");

        throw new ConflictException(
            "انبار پیش‌فرض پلتفرم تعریف نشده است. انبار مقصد را مشخص کنید یا از مدیر بخواهید انبار پلتفرم را ثبت کند.",
            "PLATFORM_WAREHOUSE_NOT_CONFIGURED");
    }

    private async Task InvalidateVariantProductCacheAsync(int variantId, CancellationToken cancellationToken)
    {
        if (_cacheService is null)
            return;

        int? productId = null;
        var variantRepo = _unitOfWork.Repository<ProductVariant>();
        if (variantRepo is not null)
        {
            var variant = await variantRepo.GetByIdAsync(variantId, cancellationToken);
            productId = variant?.ProductId;
        }

        await ProductCacheInvalidator.InvalidateProductAsync(_cacheService, productId, cancellationToken);
    }

    private async Task<IReadOnlyList<Inventory>> GetActiveRowsAsync(int listingId, CancellationToken cancellationToken)
    {
        var spec = new Spec<Inventory>()
            .Where(i => i.ListingId == listingId && i.IsActive)
            .AsTracking();

        return await _unitOfWork.Repository<Inventory>().ListAsync(spec, cancellationToken);
    }
}