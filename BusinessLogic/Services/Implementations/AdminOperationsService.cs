using Application.Common.Constants;
using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using BusinessLogic.DTOs.Operations;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BusinessLogic.Services.Implementations;

/// <summary>Phase 17 (Batch 104): پیاده‌سازی عملیات گروهی کاتالوگ، خروجی CSV، مانیتور Outbox و خوراک Sitemap.</summary>
public sealed class AdminOperationsService : IAdminOperationsService
{
    private const decimal MinimumListingPriceRial = 1_000m;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IInventoryService _inventoryService;
    private readonly ICurrentUserService _currentUser;
    private readonly TimeProvider _timeProvider;
    private readonly ICacheService? _cacheService;

    public AdminOperationsService(
        IUnitOfWork unitOfWork,
        IInventoryService inventoryService,
        ICurrentUserService currentUser,
        TimeProvider? timeProvider = null,
        ICacheService? cacheService = null)
    {
        _unitOfWork = unitOfWork;
        _inventoryService = inventoryService;
        _currentUser = currentUser;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _cacheService = cacheService;
    }

    public async Task<BulkPriceUpdateResult> BulkUpdatePricesAsync(
        BulkPriceUpdateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var hasPercentage = request.PercentageDelta.HasValue && request.PercentageDelta.Value != 0m;
        var hasFixed = request.FixedDeltaRial.HasValue && request.FixedDeltaRial.Value != 0m;

        if (!hasPercentage && !hasFixed)
            throw new UnprocessableEntityException(
                "حداقل یکی از PercentageDelta یا FixedDeltaRial باید غیرصفر باشد.",
                "VALIDATION_ERROR");

        if (request.PercentageDelta.HasValue && (request.PercentageDelta.Value <= -100m || request.PercentageDelta.Value > 1000m))
            throw new UnprocessableEntityException(
                "درصد تغییر قیمت باید بین -99.99 تا +1000 باشد.",
                "VALIDATION_ERROR");

        if (request.RoundingStepRial.HasValue && request.RoundingStepRial.Value <= 0m)
            throw new UnprocessableEntityException(
                "گام گردکردن قیمت باید بزرگ‌تر از صفر باشد.",
                "VALIDATION_ERROR");

        var hasExplicitIds = request.ListingIds is { Count: > 0 };
        if (!hasExplicitIds && !request.CategoryId.HasValue && !request.BrandId.HasValue && !request.SellerId.HasValue)
            throw new UnprocessableEntityException(
                "برای جلوگیری از تغییر ناخواستهٔ کل فروشگاه، حداقل یک فیلتر (CategoryId، BrandId، SellerId یا ListingIds) الزامی است.",
                "BULK_FILTER_REQUIRED");

        HashSet<int>? categoryIds = null;
        if (request.CategoryId.HasValue)
            categoryIds = await ResolveCategoryWithDescendantsAsync(request.CategoryId.Value, cancellationToken);

        var query = _unitOfWork.Repository<SellerProduct>()
            .Query()
            .Include(l => l.Seller)
            .Include(l => l.Variant)
            .ThenInclude(v => v.Product)
            .ThenInclude(p => p.Subcategory)
            .AsQueryable();

        if (!request.DryRun)
            query = query.AsTracking();
        else
            query = query.AsNoTracking();

        if (hasExplicitIds)
        {
            var ids = request.ListingIds!.Distinct().ToList();
            query = query.Where(l => ids.Contains(l.ListingId));
        }

        if (request.SellerId.HasValue)
            query = query.Where(l => l.SellerId == request.SellerId.Value);

        if (request.BrandId.HasValue)
            query = query.Where(l => l.Variant.Product.BrandId == request.BrandId.Value);

        var listings = await query.OrderBy(l => l.ListingId).ToListAsync(cancellationToken);

        if (categoryIds is not null)
        {
            listings = listings
                .Where(l =>
                {
                    var catId = l.Variant?.Product?.CategoryId ?? l.Variant?.Product?.Subcategory?.CategoryId;
                    return catId.HasValue && categoryIds.Contains(catId.Value);
                })
                .ToList();
        }

        // Phase 17 (Batch 111): کنترل مالکیت فروشنده در به‌روزرسانی گروهی قیمت (هم‌سو با موجودی).
        var canManageAllSellers = await _currentUser.HasPermissionAsync(PermissionCodes.SellerManage, cancellationToken);
        var canWriteOwnCatalog = !canManageAllSellers
            && await _currentUser.HasPermissionAsync(PermissionCodes.CatalogProductsWrite, cancellationToken);
        if (!canManageAllSellers)
        {
            foreach (var listing in listings)
            {
                if (!canWriteOwnCatalog || listing.Seller?.IsStoreDefault != true)
                    throw new ForbiddenException(
                        "برای تغییر قیمت این پیشنهاد فروش دسترسی ندارید.",
                        "FORBIDDEN");
            }
        }

        var previews = new List<BulkPriceUpdateItemPreview>(Math.Min(listings.Count, 100));
        var updatedCount = 0;

        foreach (var listing in listings)
        {
            var newPrice = ApplyPriceFormula(listing.Price, request.PercentageDelta, request.FixedDeltaRial, request.RoundingStepRial);
            if (newPrice < MinimumListingPriceRial)
                throw new UnprocessableEntityException(
                    $"قیمت جدید پیشنهاد فروش {listing.ListingId} کمتر از حداقل مجاز ({MinimumListingPriceRial:N0} ریال) می‌شود.",
                    "BULK_PRICE_BELOW_MINIMUM");

            decimal? newCompareAt = listing.CompareAtPrice;
            if (request.UpdateCompareAtPrice && listing.CompareAtPrice.HasValue)
            {
                var computedCompare = ApplyPriceFormula(listing.CompareAtPrice.Value, request.PercentageDelta, request.FixedDeltaRial, request.RoundingStepRial);
                newCompareAt = Math.Max(computedCompare, newPrice);
            }

            if (previews.Count < 100)
            {
                previews.Add(new BulkPriceUpdateItemPreview
                {
                    ListingId = listing.ListingId,
                    ProductName = listing.Variant?.Product?.Name ?? string.Empty,
                    VariantName = listing.Variant?.Name ?? listing.Variant?.Sku ?? string.Empty,
                    OldPrice = listing.Price,
                    NewPrice = newPrice,
                    OldCompareAtPrice = listing.CompareAtPrice,
                    NewCompareAtPrice = newCompareAt
                });
            }

            if (!request.DryRun && (listing.Price != newPrice || listing.CompareAtPrice != newCompareAt))
            {
                listing.Price = newPrice;
                listing.CompareAtPrice = newCompareAt;
                _unitOfWork.Repository<SellerProduct>().Update(listing);
                updatedCount++;
            }
        }

        if (!request.DryRun && updatedCount > 0)
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await ProductCacheInvalidator.InvalidateAllAsync(_cacheService, cancellationToken);
        }

        return new BulkPriceUpdateResult
        {
            DryRun = request.DryRun,
            MatchedCount = listings.Count,
            UpdatedCount = request.DryRun ? 0 : updatedCount,
            Items = previews
        };
    }

    public async Task<BulkStockUpdateResult> BulkUpdateStockAsync(
        BulkStockUpdateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Items is null || request.Items.Count == 0)
            throw new UnprocessableEntityException("فهرست اقلام موجودی نمی‌تواند خالی باشد.", "VALIDATION_ERROR");

        if (request.Items.Count > 200)
            throw new UnprocessableEntityException("در هر درخواست حداکثر ۲۰۰ قلم قابل به‌روزرسانی است.", "VALIDATION_ERROR");

        var results = new List<BulkStockItemResult>(request.Items.Count);

        // Phase 17 (Batch 110): تمام تغییرات در یک تراکنش واحد انجام می‌شوند و کاهش موجودی کنترل مالکیت دارد.
        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            foreach (var item in request.Items)
            {
                if (item.DeltaQuantity == 0m)
                    throw new UnprocessableEntityException("مقدار تغییر موجودی نمی‌تواند صفر باشد.", "VALIDATION_ERROR");

                if (item.DeltaQuantity > 0m)
                {
                    var stockDto = await _inventoryService.AddStockAsync(
                        item.ListingId,
                        item.WarehouseId,
                        item.DeltaQuantity,
                        cancellationToken);

                    results.Add(new BulkStockItemResult
                    {
                        ListingId = item.ListingId,
                        AvailableQuantity = stockDto.AvailableQuantity
                    });
                }
                else
                {
                    var listing = await _unitOfWork.Repository<SellerProduct>()
                        .GetByIdAsync(item.ListingId, cancellationToken)
                        ?? throw new NotFoundException("پیشنهاد فروش یافت نشد.", "LISTING_NOT_FOUND");

                    await EnsureCanManageListingForBulkStockAsync(listing, cancellationToken);

                    var decrease = Math.Abs(item.DeltaQuantity);
                    await _inventoryService.ReserveAsync(item.ListingId, decrease, cancellationToken);
                    await _unitOfWork.SaveChangesAsync(cancellationToken);
                    var available = await _inventoryService.GetAvailableAsync(item.ListingId, cancellationToken);

                    results.Add(new BulkStockItemResult
                    {
                        ListingId = item.ListingId,
                        AvailableQuantity = available
                    });
                }
            }

            await _unitOfWork.CommitTransactionAsync(cancellationToken);
            await ProductCacheInvalidator.InvalidateAllAsync(_cacheService, cancellationToken);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }

        return new BulkStockUpdateResult
        {
            UpdatedCount = results.Count,
            Items = results
        };
    }

    private async Task EnsureCanManageListingForBulkStockAsync(SellerProduct listing, CancellationToken cancellationToken)
    {
        if (await _currentUser.HasPermissionAsync(PermissionCodes.SellerManage, cancellationToken))
            return;

        if (await _currentUser.HasPermissionAsync(PermissionCodes.CatalogProductsWrite, cancellationToken))
        {
            var listingSeller = await _unitOfWork.Repository<Seller>().GetByIdAsync(listing.SellerId, cancellationToken);
            if (listingSeller?.IsStoreDefault == true)
                return;
        }

        throw new ForbiddenException(
            "برای تغییر موجودی این پیشنهاد فروش دسترسی ندارید.",
            "FORBIDDEN");
    }

    public async Task<byte[]> ExportOrdersCsvAsync(
        DateTime? fromUtc,
        DateTime? toUtc,
        OrderStatus? status,
        CancellationToken cancellationToken = default)
    {
        var query = _unitOfWork.Repository<Order>()
            .Query()
            .AsNoTracking()
            .AsQueryable();

        if (fromUtc.HasValue)
            query = query.Where(o => o.OrderDate >= fromUtc.Value);

        if (toUtc.HasValue)
            query = query.Where(o => o.OrderDate <= toUtc.Value);

        if (status.HasValue)
            query = query.Where(o => o.Status == status.Value);

        var rows = await query
            .OrderByDescending(o => o.OrderDate)
            .ThenByDescending(o => o.OrderId)
            .Take(10_000)
            .Select(o => new
            {
                o.OrderId,
                o.OrderNumber,
                o.OrderDate,
                o.Status,
                o.CustomerId,
                o.ShippingFullName,
                o.ShippingPhoneNumber,
                o.ShippingProvince,
                o.ShippingCity,
                o.DiscountAmount,
                o.ShippingCost,
                o.TotalAmount,
                o.PaymentMethod,
                o.WalletAmountUsed,
                o.PaidAtUtc
            })
            .ToListAsync(cancellationToken);

        var sb = new StringBuilder();
        sb.AppendLine("OrderId,OrderNumber,OrderDateUtc,Status,CustomerId,Recipient,Phone,Province,City,DiscountRial,ShippingRial,TotalRial,PaymentMethod,WalletAmountUsedRial,PaidAtUtc");

        foreach (var r in rows)
        {
            sb.Append(r.OrderId.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(CsvEscape(r.OrderNumber)).Append(',')
              .Append(CsvEscape(r.OrderDate.ToString("O", CultureInfo.InvariantCulture))).Append(',')
              .Append(CsvEscape(r.Status.ToString())).Append(',')
              .Append(r.CustomerId.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(CsvEscape(r.ShippingFullName)).Append(',')
              .Append(CsvEscape(r.ShippingPhoneNumber)).Append(',')
              .Append(CsvEscape(r.ShippingProvince)).Append(',')
              .Append(CsvEscape(r.ShippingCity)).Append(',')
              .Append(decimal.Truncate(r.DiscountAmount).ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(decimal.Truncate(r.ShippingCost).ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(decimal.Truncate(r.TotalAmount).ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(CsvEscape(r.PaymentMethod.ToString())).Append(',')
              .Append(decimal.Truncate(r.WalletAmountUsed).ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(CsvEscape(r.PaidAtUtc?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty))
              .AppendLine();
        }

        return EncodeUtf8WithBom(sb.ToString());
    }

    public async Task<byte[]> ExportProductsCsvAsync(
        int? categoryId,
        bool includeInactive,
        CancellationToken cancellationToken = default)
    {
        HashSet<int>? categoryIds = null;
        if (categoryId.HasValue)
            categoryIds = await ResolveCategoryWithDescendantsAsync(categoryId.Value, cancellationToken);

        var query = _unitOfWork.Repository<Product>()
            .Query()
            .AsNoTracking()
            .Include(p => p.Brand)
            .Include(p => p.Category)
            .Include(p => p.Subcategory)
            .Include(p => p.Variants)
            .ThenInclude(v => v.Listings)
            .ThenInclude(l => l.Inventories)
            .AsQueryable();

        if (!includeInactive)
            query = query.Where(p => p.IsActive);

        var products = await query.OrderBy(p => p.ProductId).Take(10_000).ToListAsync(cancellationToken);

        if (categoryIds is not null)
        {
            products = products
                .Where(p =>
                {
                    var catId = p.CategoryId ?? p.Subcategory?.CategoryId;
                    return catId.HasValue && categoryIds.Contains(catId.Value);
                })
                .ToList();
        }

        var sb = new StringBuilder();
        sb.AppendLine("ProductId,Slug,Name,IsActive,Category,Brand,Unit,VariantCount,MinActivePriceRial,TotalAvailableStock");

        foreach (var p in products)
        {
            var activeListings = p.Variants
                .Where(v => v.IsActive)
                .SelectMany(v => v.Listings)
                .Where(l => l.Status == SellerProductStatus.Active)
                .ToList();

            var minPrice = activeListings.Count > 0 ? activeListings.Min(l => l.Price) : 0m;
            var totalStock = activeListings
                .SelectMany(l => l.Inventories)
                .Where(i => i.IsActive)
                .Sum(i => i.Quantity);

            sb.Append(p.ProductId.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(CsvEscape(p.Slug)).Append(',')
              .Append(CsvEscape(p.Name)).Append(',')
              .Append(p.IsActive ? "true" : "false").Append(',')
              .Append(CsvEscape(p.Category?.CategoryName ?? p.Subcategory?.SubcategoryName ?? string.Empty)).Append(',')
              .Append(CsvEscape(p.Brand?.Name ?? string.Empty)).Append(',')
              .Append(CsvEscape(p.Unit.ToString())).Append(',')
              .Append(p.Variants.Count.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(decimal.Truncate(minPrice).ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(totalStock.ToString("0.##", CultureInfo.InvariantCulture))
              .AppendLine();
        }

        return EncodeUtf8WithBom(sb.ToString());
    }

    public async Task<PagedResult<OutboxMessageAdminDto>> GetOutboxMessagesAsync(
        OutboxMessageStatus? status,
        string? eventType,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, 100);

        var query = _unitOfWork.Repository<OutboxMessage>()
            .Query()
            .AsNoTracking()
            .AsQueryable();

        if (status.HasValue)
            query = query.Where(m => m.Status == status.Value);

        if (!string.IsNullOrWhiteSpace(eventType))
        {
            var trimmed = eventType.Trim();
            query = query.Where(m => m.EventType == trimmed);
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(m => m.CreatedAtUtc)
            .ThenByDescending(m => m.OutboxMessageId)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<OutboxMessageAdminDto>
        {
            Items = items.Select(MapOutbox).ToList(),
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total
        };
    }

    public async Task<OutboxMessageAdminDto> RetryOutboxMessageAsync(long outboxMessageId, CancellationToken cancellationToken = default)
    {
        var msg = await _unitOfWork.Repository<OutboxMessage>()
            .FirstOrDefaultAsync(
                new Spec<OutboxMessage>()
                    .Where(m => m.OutboxMessageId == outboxMessageId)
                    .AsTracking(),
                cancellationToken)
            ?? throw new NotFoundException("پیام Outbox یافت نشد.", "OUTBOX_NOT_FOUND");

        if (msg.Status != OutboxMessageStatus.Failed)
            throw new ConflictException(
                "فقط پیام‌های ناموفق (Failed) قابل ارسال مجدد هستند.",
                "OUTBOX_NOT_FAILED");

        msg.RequeueForRetry(_timeProvider.GetUtcNow().UtcDateTime);
        _unitOfWork.Repository<OutboxMessage>().Update(msg);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return MapOutbox(msg);
    }

    public async Task<SitemapFeedDto> GetSitemapFeedAsync(CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var products = await _unitOfWork.Repository<Product>()
            .Query()
            .AsNoTracking()
            .Where(p => p.IsActive && !string.IsNullOrEmpty(p.Slug))
            .OrderBy(p => p.ProductId)
            .Select(p => new SitemapEntryDto { Slug = p.Slug, LastModifiedUtc = p.ModifiedOn })
            .ToListAsync(cancellationToken);

        var categories = await _unitOfWork.Repository<ProductCategory>()
            .Query()
            .AsNoTracking()
            .Where(c => c.IsActive && !string.IsNullOrEmpty(c.Slug))
            .OrderBy(c => c.CategoryId)
            .Select(c => new SitemapEntryDto { Slug = c.Slug, LastModifiedUtc = c.ModifiedOn })
            .ToListAsync(cancellationToken);

        var collections = await _unitOfWork.Repository<ProductCollection>()
            .Query()
            .AsNoTracking()
            .Where(c => c.IsActive
                && (!c.StartsAtUtc.HasValue || c.StartsAtUtc <= now)
                && (!c.EndsAtUtc.HasValue || c.EndsAtUtc >= now))
            .OrderBy(c => c.SortOrder)
            .Select(c => new SitemapEntryDto { Slug = c.Slug, LastModifiedUtc = c.ModifiedOn })
            .ToListAsync(cancellationToken);

        var brands = await _unitOfWork.Repository<Brand>()
            .Query()
            .AsNoTracking()
            .Where(b => b.IsActive && !string.IsNullOrEmpty(b.Slug))
            .OrderBy(b => b.BrandId)
            .Select(b => new SitemapEntryDto { Slug = b.Slug, LastModifiedUtc = b.ModifiedOn })
            .ToListAsync(cancellationToken);

        var pages = await _unitOfWork.Repository<StaticPage>()
            .Query()
            .AsNoTracking()
            .Where(p => p.IsPublished && !string.IsNullOrEmpty(p.Slug))
            .OrderBy(p => p.StaticPageId)
            .Select(p => new SitemapEntryDto { Slug = p.Slug, LastModifiedUtc = p.ModifiedOn })
            .ToListAsync(cancellationToken);

        return new SitemapFeedDto
        {
            GeneratedAtUtc = now,
            Products = products,
            Categories = categories,
            Collections = collections,
            Brands = brands,
            Pages = pages
        };
    }

    private static decimal ApplyPriceFormula(
        decimal currentPrice,
        decimal? percentageDelta,
        decimal? fixedDeltaRial,
        decimal? roundingStepRial)
    {
        var updated = currentPrice;

        if (percentageDelta.HasValue && percentageDelta.Value != 0m)
            updated *= (100m + percentageDelta.Value) / 100m;

        if (fixedDeltaRial.HasValue && fixedDeltaRial.Value != 0m)
            updated += fixedDeltaRial.Value;

        if (roundingStepRial.HasValue && roundingStepRial.Value > 0m)
        {
            var step = RialMoney.Round(roundingStepRial.Value);
            if (step > 0m)
                updated = Math.Round(updated / step, 0, MidpointRounding.AwayFromZero) * step;
        }

        return RialMoney.Round(updated);
    }

    private async Task<HashSet<int>> ResolveCategoryWithDescendantsAsync(int rootCategoryId, CancellationToken cancellationToken)
    {
        var all = await _unitOfWork.Repository<ProductCategory>()
            .Query()
            .AsNoTracking()
            .Select(c => new { c.CategoryId, c.ParentCategoryId })
            .ToListAsync(cancellationToken);

        var childrenByParent = all
            .Where(c => c.ParentCategoryId.HasValue)
            .GroupBy(c => c.ParentCategoryId!.Value)
            .ToDictionary(g => g.Key, g => g.Select(x => x.CategoryId).ToList());

        var result = new HashSet<int> { rootCategoryId };
        var queue = new Queue<int>();
        queue.Enqueue(rootCategoryId);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!childrenByParent.TryGetValue(current, out var children))
                continue;

            foreach (var child in children)
            {
                if (result.Add(child))
                    queue.Enqueue(child);
            }
        }

        return result;
    }

    private static OutboxMessageAdminDto MapOutbox(OutboxMessage m) => new()
    {
        OutboxMessageId = m.OutboxMessageId,
        EventType = m.EventType,
        MaskedRecipientPhone = IranianPhoneNumber.Mask(m.RecipientPhone),
        Status = m.Status,
        AttemptCount = m.AttemptCount,
        CreatedAtUtc = m.CreatedAtUtc,
        NextAttemptAtUtc = m.NextAttemptAtUtc,
        ProcessedAtUtc = m.ProcessedAtUtc,
        LastError = m.LastError
    };

    private static string CsvEscape(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        // جلوگیری از تزریق فرمول در اکسل (CSV Formula Injection)
        var safe = value;
        if (safe[0] is '=' or '+' or '-' or '@')
            safe = "'" + safe;

        if (safe.IndexOfAny([',', '"', '\r', '\n']) >= 0)
            return $"\"{safe.Replace("\"", "\"\"")}\"";

        return safe;
    }

    private static byte[] EncodeUtf8WithBom(string content)
    {
        var preamble = Encoding.UTF8.GetPreamble();
        var body = Encoding.UTF8.GetBytes(content);
        var result = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
        return result;
    }
}