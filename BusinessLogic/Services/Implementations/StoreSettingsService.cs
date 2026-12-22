using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using Application.Interfaces.Security;
using Application.Options;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.Store;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Security.Cryptography;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Phase 16 (Batch 94) — مدیریت تنظیمات پویا، حالت تک‌فروشنده/مارکت‌پلیس و پیشنهاد فروش مستقیم فروشگاه.
/// </summary>
public sealed class StoreSettingsService : IStoreSettingsService
{
    public const string SettingsCacheKey = "store:settings:v1";
    private static readonly TimeSpan SettingsCacheTtl = TimeSpan.FromMinutes(5);
    private const string DefaultStoreSystemPhone = "09000000001";

    private readonly IUnitOfWork _unitOfWork;
    private readonly ICacheService _cache;
    private readonly StoreDefaultsOptions _defaults;
    private readonly IInventoryService _inventoryService;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ILogger<StoreSettingsService> _logger;
    private readonly TimeProvider _timeProvider;

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    public StoreSettingsService(
        IUnitOfWork unitOfWork,
        ICacheService cache,
        IOptions<StoreDefaultsOptions> defaults,
        IInventoryService inventoryService,
        IPasswordHasher passwordHasher,
        ILogger<StoreSettingsService> logger,
        TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _cache = cache;
        _defaults = defaults.Value;
        _inventoryService = inventoryService;
        _passwordHasher = passwordHasher;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<PublicStoreSettingsDto> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        var cached = await _cache.GetAsync<PublicStoreSettingsDto>(SettingsCacheKey, cancellationToken);
        if (cached is not null)
            return cached;

        var entity = await GetOrInitializeEntityAsync(tracking: false, cancellationToken);
        var dto = MapToDto(entity);
        await _cache.SetAsync(SettingsCacheKey, dto, SettingsCacheTtl, cancellationToken);
        return dto;
    }

    public async Task<StoreMode> GetStoreModeAsync(CancellationToken cancellationToken = default)
        => (await GetSettingsAsync(cancellationToken)).StoreMode;

    public async Task<PublicStoreSettingsDto> UpdateSettingsAsync(
        UpdateStoreSettingsDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var entity = await GetOrInitializeEntityAsync(tracking: true, cancellationToken);

        entity.StoreMode = dto.StoreMode;
        entity.StoreName = dto.StoreName.Trim();
        entity.Tagline = NormalizeOptional(dto.Tagline);
        entity.LogoUrl = NormalizeOptional(dto.LogoUrl);
        entity.FaviconUrl = NormalizeOptional(dto.FaviconUrl);
        entity.PrimaryColor = NormalizeOptional(dto.PrimaryColor);
        entity.SecondaryColor = NormalizeOptional(dto.SecondaryColor);
        entity.SupportPhone = NormalizeOptional(dto.SupportPhone);
        entity.SupportEmail = NormalizeOptional(dto.SupportEmail);
        entity.Address = NormalizeOptional(dto.Address);
        entity.EnamadHtml = NormalizeOptional(dto.EnamadHtml);
        entity.SocialLinksJson = NormalizeOptional(dto.SocialLinksJson);
        entity.SeoTitle = NormalizeOptional(dto.SeoTitle);
        entity.SeoDescription = NormalizeOptional(dto.SeoDescription);
        entity.FreeShippingThresholdRial = dto.FreeShippingThresholdRial is > 0m
            ? dto.FreeShippingThresholdRial
            : null;
        entity.CurrencyLabel = dto.CurrencyLabel.Trim();
        entity.EnableCod = dto.EnableCod;
        entity.EnableBankTransfer = dto.EnableBankTransfer;
        entity.BankTransferInstructions = NormalizeOptional(dto.BankTransferInstructions);
        entity.EnableProxyOrders = dto.EnableProxyOrders;
        entity.UpdatedAtUtc = UtcNow;

        _unitOfWork.Repository<StoreSettings>().Update(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        // اگر به حالت تک‌فروشنده رفتیم، فروشندهٔ پیش‌فرض فروشگاه بلافاصله آماده باشد.
        if (entity.StoreMode == StoreMode.SingleVendor)
            await EnsureDefaultStoreSellerAsync(cancellationToken);

        await _cache.RemoveAsync(SettingsCacheKey, cancellationToken);

        var result = MapToDto(entity);
        await _cache.SetAsync(SettingsCacheKey, result, SettingsCacheTtl, cancellationToken);

        _logger.LogInformation(
            "Store settings updated: Mode={StoreMode}, FreeShippingThreshold={FreeShippingThreshold}",
            entity.StoreMode,
            entity.FreeShippingThresholdRial);

        return result;
    }

    public async Task<Seller> EnsureDefaultStoreSellerAsync(CancellationToken cancellationToken = default)
    {
        var existing = await _unitOfWork.Repository<Seller>()
            .FirstOrDefaultAsync(
                new Spec<Seller>().Where(s => s.IsStoreDefault).AsTracking(),
                cancellationToken);

        if (existing is not null)
        {
            if (existing.Status != SellerStatus.Approved || !existing.IsActive)
            {
                existing.Status = SellerStatus.Approved;
                existing.IsActive = true;
                _unitOfWork.Repository<Seller>().Update(existing);
                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }

            return existing;
        }

        var settings = await GetOrInitializeEntityAsync(tracking: false, cancellationToken);
        var owner = await EnsureSystemStoreUserAsync(cancellationToken);

        var desiredName = string.IsNullOrWhiteSpace(settings.StoreName)
            ? "فروشگاه رسمی"
            : settings.StoreName.Trim();

        var storeName = await ResolveUniqueStoreNameAsync(desiredName, cancellationToken);
        var slug = await ResolveUniqueSlugAsync("official-store", cancellationToken);

        var seller = new Seller
        {
            UserId = owner.UserId,
            StoreName = storeName,
            Slug = slug,
            Description = "فروشندهٔ رسمی و پیش‌فرض فروشگاه",
            Status = SellerStatus.Approved,
            KycStatus = SellerKycStatus.Approved,
            IsActive = true,
            IsStoreDefault = true,
            CommissionRate = 0m
        };

        try
        {
            await _unitOfWork.Repository<Seller>().AddAsync(seller, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("Default store seller {SellerId} provisioned automatically.", seller.SellerId);
            return seller;
        }
        catch (DbUpdateException)
        {
            var raced = await _unitOfWork.Repository<Seller>()
                .FirstOrDefaultAsync(new Spec<Seller>().Where(s => s.IsStoreDefault), cancellationToken);
            if (raced is not null)
                return raced;

            throw;
        }
    }

    public async Task<StoreOfferDto> UpsertStoreOfferAsync(
        int productId,
        int variantId,
        UpsertStoreOfferDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var variant = await _unitOfWork.Repository<ProductVariant>()
            .FirstOrDefaultAsync(
                new Spec<ProductVariant>()
                    .Where(v => v.VariantId == variantId && v.ProductId == productId)
                    .Include(v => v.Product),
                cancellationToken)
            ?? throw new NotFoundException("تنوع محصول یافت نشد.", "VARIANT_NOT_FOUND");

        if (!variant.IsActive || variant.Product is null || !variant.Product.IsActive)
            throw new ConflictException("این محصول یا واریانت غیرفعال است و امکان ثبت پیشنهاد فروش وجود ندارد.", "PRODUCT_INACTIVE");

        var defaultSeller = await EnsureDefaultStoreSellerAsync(cancellationToken);

        var listing = await _unitOfWork.Repository<SellerProduct>()
            .FirstOrDefaultAsync(
                new Spec<SellerProduct>()
                    .Where(l => l.SellerId == defaultSeller.SellerId && l.VariantId == variant.VariantId)
                    .AsTracking(),
                cancellationToken);

        if (listing is null)
        {
            listing = new SellerProduct
            {
                SellerId = defaultSeller.SellerId,
                VariantId = variant.VariantId,
                Price = dto.Price,
                CompareAtPrice = dto.CompareAtPrice,
                SaleStartsAtUtc = dto.SaleStartsAtUtc,
                SaleEndsAtUtc = dto.SaleEndsAtUtc,
                Status = dto.Status
            };
            await _unitOfWork.Repository<SellerProduct>().AddAsync(listing, cancellationToken);
        }
        else
        {
            listing.Price = dto.Price;
            listing.CompareAtPrice = dto.CompareAtPrice;
            listing.SaleStartsAtUtc = dto.SaleStartsAtUtc;
            listing.SaleEndsAtUtc = dto.SaleEndsAtUtc;
            listing.Status = dto.Status;
            _unitOfWork.Repository<SellerProduct>().Update(listing);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        if (dto.AddedQuantity is > 0m)
        {
            await _inventoryService.AddStockAsync(
                listing.ListingId,
                dto.WarehouseId,
                dto.AddedQuantity.Value,
                cancellationToken);
        }

        await ProductCacheInvalidator.InvalidateProductAsync(_cache, productId, cancellationToken);

        var available = await _inventoryService.GetAvailableAsync(listing.ListingId, cancellationToken);
        var now = UtcNow;
        var hasActiveSale = listing.CompareAtPrice.HasValue
            && listing.CompareAtPrice.Value > listing.Price
            && (!listing.SaleStartsAtUtc.HasValue || listing.SaleStartsAtUtc.Value <= now)
            && (!listing.SaleEndsAtUtc.HasValue || listing.SaleEndsAtUtc.Value >= now);

        return new StoreOfferDto
        {
            ListingId = listing.ListingId,
            SellerId = listing.SellerId,
            ProductId = productId,
            VariantId = listing.VariantId,
            Price = listing.Price,
            CompareAtPrice = listing.CompareAtPrice,
            DiscountPercent = hasActiveSale
                ? (int)Math.Round((double)((listing.CompareAtPrice!.Value - listing.Price) / listing.CompareAtPrice.Value * 100m))
                : null,
            SaleStartsAtUtc = listing.SaleStartsAtUtc,
            SaleEndsAtUtc = listing.SaleEndsAtUtc,
            Status = listing.Status,
            AvailableQuantity = available
        };
    }

    private async Task<StoreSettings> GetOrInitializeEntityAsync(bool tracking, CancellationToken cancellationToken)
    {
        var spec = new Spec<StoreSettings>().Where(s => s.Id == StoreSettings.SingletonId);
        if (tracking)
            spec.AsTracking();

        var entity = await _unitOfWork.Repository<StoreSettings>().FirstOrDefaultAsync(spec, cancellationToken);
        if (entity is not null)
            return entity;

        entity = new StoreSettings
        {
            Id = StoreSettings.SingletonId,
            StoreMode = _defaults.InitialStoreMode,
            StoreName = string.IsNullOrWhiteSpace(_defaults.StoreName) ? "فروشگاه آنلاین" : _defaults.StoreName.Trim(),
            CurrencyLabel = string.IsNullOrWhiteSpace(_defaults.CurrencyLabel) ? "ریال" : _defaults.CurrencyLabel.Trim(),
            UpdatedAtUtc = UtcNow
        };

        try
        {
            await _unitOfWork.Repository<StoreSettings>().AddAsync(entity, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return entity;
        }
        catch (DbUpdateException)
        {
            var reloadSpec = new Spec<StoreSettings>().Where(s => s.Id == StoreSettings.SingletonId);
            if (tracking)
                reloadSpec.AsTracking();

            return await _unitOfWork.Repository<StoreSettings>().FirstOrDefaultAsync(reloadSpec, cancellationToken)
                ?? throw new InvalidOperationException("Failed to initialize StoreSettings singleton row.");
        }
    }

    private async Task<User> EnsureSystemStoreUserAsync(CancellationToken cancellationToken)
    {
        var existing = await _unitOfWork.Repository<User>()
            .FirstOrDefaultAsync(new Spec<User>().Where(u => u.PhoneNumber == DefaultStoreSystemPhone), cancellationToken);

        if (existing is not null)
        {
            var hasSeller = await _unitOfWork.Repository<Seller>()
                .AnyAsync(s => s.UserId == existing.UserId, cancellationToken);
            if (!hasSeller)
                return existing;
        }

        var candidatePhone = DefaultStoreSystemPhone;
        for (var suffix = 2; suffix < 100 && await _unitOfWork.Repository<User>().AnyAsync(u => u.PhoneNumber == candidatePhone, cancellationToken); suffix++)
            candidatePhone = $"090000000{suffix:D2}";

        var unusablePassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var user = new User
        {
            FirstName = "فروشگاه",
            LastName = "رسمی",
            PhoneNumber = candidatePhone,
            PasswordHash = _passwordHasher.Hash(unusablePassword),
            IsActive = false,
            IsSystem = true
        };

        await _unitOfWork.Repository<User>().AddAsync(user, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return user;
    }

    private async Task<string> ResolveUniqueStoreNameAsync(string baseName, CancellationToken cancellationToken)
    {
        if (!await _unitOfWork.Repository<Seller>().AnyAsync(s => s.StoreName == baseName, cancellationToken))
            return baseName;

        for (var i = 1; i <= 50; i++)
        {
            var candidate = $"{baseName} (رسمی {i})";
            if (!await _unitOfWork.Repository<Seller>().AnyAsync(s => s.StoreName == candidate, cancellationToken))
                return candidate;
        }

        return $"OfficialStore-{Guid.NewGuid():N}"[..32];
    }

    private async Task<string> ResolveUniqueSlugAsync(string baseSlug, CancellationToken cancellationToken)
    {
        if (!await _unitOfWork.Repository<Seller>().AnyAsync(s => s.Slug == baseSlug, cancellationToken))
            return baseSlug;

        for (var i = 1; i <= 50; i++)
        {
            var candidate = $"{baseSlug}-{i}";
            if (!await _unitOfWork.Repository<Seller>().AnyAsync(s => s.Slug == candidate, cancellationToken))
                return candidate;
        }

        return $"{baseSlug}-{Guid.NewGuid():N}"[..32];
    }

    private static string? NormalizeOptional(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static PublicStoreSettingsDto MapToDto(StoreSettings entity) => new()
    {
        StoreMode = entity.StoreMode,
        StoreName = entity.StoreName,
        Tagline = entity.Tagline,
        LogoUrl = entity.LogoUrl,
        FaviconUrl = entity.FaviconUrl,
        PrimaryColor = entity.PrimaryColor,
        SecondaryColor = entity.SecondaryColor,
        SupportPhone = entity.SupportPhone,
        SupportEmail = entity.SupportEmail,
        Address = entity.Address,
        EnamadHtml = entity.EnamadHtml,
        SocialLinksJson = entity.SocialLinksJson,
        SeoTitle = entity.SeoTitle,
        SeoDescription = entity.SeoDescription,
        FreeShippingThresholdRial = entity.FreeShippingThresholdRial,
        CurrencyLabel = entity.CurrencyLabel,
        EnableCod = entity.EnableCod,
        EnableBankTransfer = entity.EnableBankTransfer,
        BankTransferInstructions = entity.BankTransferInstructions,
        EnableProxyOrders = entity.EnableProxyOrders,
        UpdatedAtUtc = entity.UpdatedAtUtc
    };
}