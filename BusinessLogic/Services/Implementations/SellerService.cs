using Application.Common.Constants;
using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using AutoMapper;
using BusinessLogic.DTOs.Listing;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.Seller;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using BusinessLogic.Validators.Seller;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Phase 2 — CRUD فروشنده و پیشنهاد فروش (Listing).
/// قواعد کسب‌وکار اینجا نگه داشته می‌شوند تا Controller لاغر بماند.
/// </summary>
public sealed class SellerService : ISellerService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMapper _mapper;
    private readonly ICurrentUserService _currentUserService;
    private readonly ILogger<SellerService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly ICacheService? _cacheService;

    public SellerService(
        IUnitOfWork unitOfWork,
        IMapper mapper,
        ICurrentUserService currentUserService,
        ILogger<SellerService> logger,
        TimeProvider? timeProvider = null,
        ICacheService? cacheService = null)
    {
        _unitOfWork = unitOfWork;
        _mapper = mapper;
        _currentUserService = currentUserService;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _cacheService = cacheService;
    }

    public SellerService(
        IUnitOfWork unitOfWork,
        IMapper mapper,
        ILogger<SellerService> logger)
        : this(unitOfWork, mapper, null!, logger)
    {
    }

    #region Seller

    public async Task<SellerDto> CreateAsync(CreateSellerDto dto, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(dto.StoreName))
            throw new BusinessException("نام فروشگاه الزامی است.", "SELLER_STORE_NAME_REQUIRED");

        var user = await _unitOfWork.Repository<User>().GetByIdAsync(dto.UserId, cancellationToken);
        if (user == null)
            throw new NotFoundException("کاربر یافت نشد.", "USER_NOT_FOUND");

        // UserId یکتاست ⇒ رابطه ۱:۱ (Design Spec §۵.۱)
        var alreadySeller = await _unitOfWork.Repository<Seller>()
            .AnyAsync(s => s.UserId == dto.UserId, cancellationToken);
        if (alreadySeller)
            throw new ConflictException("این کاربر از قبل یک فروشگاه دارد.", "SELLER_ALREADY_EXISTS");

        var nameTaken = await _unitOfWork.Repository<Seller>()
            .AnyAsync(s => s.StoreName == dto.StoreName, cancellationToken);
        if (nameTaken)
            throw new ConflictException("نام فروشگاه تکراری است.", "SELLER_STORE_NAME_DUPLICATE");

        var normalizedSlug = string.IsNullOrWhiteSpace(dto.Slug) ? null : dto.Slug.Trim();
        if (normalizedSlug is not null)
        {
            var slugTaken = await _unitOfWork.Repository<Seller>()
                .AnyAsync(s => s.Slug == normalizedSlug, cancellationToken);
            if (slugTaken)
                throw new ConflictException("شناسه URL فروشگاه تکراری است.", "SELLER_SLUG_DUPLICATE");
        }

        var entity = _mapper.Map<Seller>(dto);
        entity.Slug = normalizedSlug;

        // فروشندهٔ تازه هرگز Approved شروع نمی‌کند.
        entity.Status = SellerStatus.Pending;
        entity.IsActive = true;

        await _unitOfWork.Repository<Seller>().AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Seller {SellerId} created for user {UserId}", entity.SellerId, entity.UserId);

        return _mapper.Map<SellerDto>(entity);
    }

    /// <summary>
    /// Phase 7: میانگین امتیاز را فقط از نظرات تأییدشده و در یک کوئری محاسبه می‌کند،
    /// سپس روی DTOها اعمال می‌کند. ستون ذخیره‌شده نداریم تا داده تکراری و کهنه نشود.
    /// </summary>
    /// <summary>
    /// Phase 8 (R36): پروفایل فروشگاهِ کاربر جاری.
    ///
    /// بدون این متد، فروشنده باید sellerId خودش را حدس بزند و همان کلاس
    /// اشتباه IDOR (فاز ۴) دوباره باز می‌شد.
    /// </summary>
    public async Task<SellerDto?> GetByUserIdAsync(int userId, CancellationToken cancellationToken = default)
    {
        var seller = await _unitOfWork.Repository<Seller>()
            .FirstOrDefaultAsync(new Spec<Seller>()
                .Where(s => s.UserId == userId)
                .Include(s => s.BankAccount), cancellationToken);

        if (seller is null)
            return null;

        var dto = _mapper.Map<SellerDto>(seller);
        return dto;
    }

    public async Task<SellerDto> GetByIdAsync(int sellerId, CancellationToken cancellationToken = default)
    {
        var entity = await _unitOfWork.Repository<Seller>()
            .FirstOrDefaultAsync(new Spec<Seller>()
                .Where(s => s.SellerId == sellerId)
                .Include(s => s.BankAccount), cancellationToken);
        if (entity == null)
            throw new NotFoundException("فروشنده یافت نشد.", "SELLER_NOT_FOUND");

        var dto = _mapper.Map<SellerDto>(entity);

        return dto;
    }

    /// <summary>
    /// Batch 50: نمای عمومی فقط برای فروشندهٔ تأییدشده و فعال. برای بقیه 404 برمی‌گردد تا وجود
    /// فروشندهٔ در انتظار/تعلیق لو نرود. هیچ شناسهٔ کاربر، مدرک KYC یا دادهٔ بانکی در خروجی نیست.
    /// </summary>
    public async Task<SellerPublicDto> GetPublicByIdAsync(int sellerId, CancellationToken cancellationToken = default)
    {
        var entity = await _unitOfWork.Repository<Seller>()
            .FirstOrDefaultAsync(new Spec<Seller>()
                .Where(s => s.SellerId == sellerId && s.Status == SellerStatus.Approved && s.IsActive),
                cancellationToken);

        if (entity is null)
            throw new NotFoundException("فروشنده یافت نشد.", "SELLER_NOT_FOUND");

        return _mapper.Map<SellerPublicDto>(entity);
    }

    public async Task<SellerPublicDto> GetPublicBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        var normalized = slug?.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
            throw new NotFoundException("فروشنده یافت نشد.", "SELLER_NOT_FOUND");

        var entity = await _unitOfWork.Repository<Seller>()
            .FirstOrDefaultAsync(new Spec<Seller>()
                .Where(s => s.Slug == normalized && s.Status == SellerStatus.Approved && s.IsActive),
                cancellationToken);

        if (entity is null)
            throw new NotFoundException("فروشنده یافت نشد.", "SELLER_NOT_FOUND");

        return _mapper.Map<SellerPublicDto>(entity);
    }

    public async Task<PagedResult<SellerDto>> GetAllAsync(int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default)
    {
        (pageNumber, pageSize) = NormalizePage(pageNumber, pageSize);

        var spec = new Spec<Seller>()
            .Include(s => s.BankAccount)
            .OrderBy(s => s.StoreName);

        var repository = _unitOfWork.Repository<Seller>();
        var total = await repository.CountAsync(spec, cancellationToken);
        var rows = await repository.ListAsync(spec.ApplyPaging((pageNumber - 1) * pageSize, pageSize), cancellationToken);

        // Phase 9 (R33): امتیاز از ستون کش‌شدهٔ Seller خوانده می‌شود؛ کوئری اضافی لازم نیست.
        return new PagedResult<SellerDto>
        {
            Items = rows.Select(s => _mapper.Map<SellerDto>(s)).ToList(),
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total
        };
    }

    public async Task<SellerDto> UpdateProfileAsync(int sellerId, UpdateSellerProfileDto dto, CancellationToken cancellationToken = default)
    {
        var entity = await _unitOfWork.Repository<Seller>().GetByIdAsync(sellerId, cancellationToken);
        if (entity == null)
            throw new NotFoundException("فروشنده یافت نشد.", "SELLER_NOT_FOUND");

        var nameTaken = await _unitOfWork.Repository<Seller>()
            .AnyAsync(s => s.StoreName == dto.StoreName && s.SellerId != sellerId, cancellationToken);
        if (nameTaken)
            throw new ConflictException("نام فروشگاه تکراری است.", "SELLER_STORE_NAME_DUPLICATE");

        var normalizedSlug = string.IsNullOrWhiteSpace(dto.Slug) ? null : dto.Slug.Trim();
        if (normalizedSlug is not null)
        {
            var slugTaken = await _unitOfWork.Repository<Seller>()
                .AnyAsync(s => s.Slug == normalizedSlug && s.SellerId != sellerId, cancellationToken);
            if (slugTaken)
                throw new ConflictException("شناسه URL فروشگاه تکراری است.", "SELLER_SLUG_DUPLICATE");
        }

        _mapper.Map(dto, entity);
        entity.Slug = normalizedSlug;

        _unitOfWork.Repository<Seller>().Update(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await ProductCacheInvalidator.InvalidateAllAsync(_cacheService, cancellationToken);

        _logger.LogInformation("Seller profile {SellerId} updated", sellerId);

        await LoadBankAccountAsync(entity, cancellationToken);
        return _mapper.Map<SellerDto>(entity);
    }

    public async Task<SellerDto> UpdateAsync(int sellerId, UpdateSellerDto dto, CancellationToken cancellationToken = default)
    {
        var entity = await _unitOfWork.Repository<Seller>().GetByIdAsync(sellerId, cancellationToken);
        if (entity == null)
            throw new NotFoundException("فروشنده یافت نشد.", "SELLER_NOT_FOUND");

        var nameTaken = await _unitOfWork.Repository<Seller>()
            .AnyAsync(s => s.StoreName == dto.StoreName && s.SellerId != sellerId, cancellationToken);
        if (nameTaken)
            throw new ConflictException("نام فروشگاه تکراری است.", "SELLER_STORE_NAME_DUPLICATE");

        var normalizedSlug = string.IsNullOrWhiteSpace(dto.Slug) ? null : dto.Slug.Trim();
        if (normalizedSlug is not null)
        {
            var slugTaken = await _unitOfWork.Repository<Seller>()
                .AnyAsync(s => s.Slug == normalizedSlug && s.SellerId != sellerId, cancellationToken);
            if (slugTaken)
                throw new ConflictException("شناسه URL فروشگاه تکراری است.", "SELLER_SLUG_DUPLICATE");
        }

        _mapper.Map(dto, entity);
        entity.Slug = normalizedSlug;

        // M7.11: Cascade seller suspension or deactivation to all active listings
        if (entity.Status == SellerStatus.Suspended || entity.Status == SellerStatus.Rejected || !entity.IsActive)
        {
            var activeListings = await _unitOfWork.Repository<SellerProduct>()
                .ListAsync(new Spec<SellerProduct>().Where(l => l.SellerId == sellerId && l.Status == SellerProductStatus.Active).AsTracking(), cancellationToken);
            foreach (var listing in activeListings)
            {
                listing.Status = SellerProductStatus.Inactive;
                _unitOfWork.Repository<SellerProduct>().Update(listing);
            }
        }

        _unitOfWork.Repository<Seller>().Update(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await ProductCacheInvalidator.InvalidateAllAsync(_cacheService, cancellationToken);

        _logger.LogInformation("Seller {SellerId} updated to status {Status}", sellerId, entity.Status);

        await LoadBankAccountAsync(entity, cancellationToken);
        return _mapper.Map<SellerDto>(entity);
    }

    public async Task DeleteAsync(int sellerId, CancellationToken cancellationToken = default)
    {
        var entity = await _unitOfWork.Repository<Seller>().GetByIdAsync(sellerId, cancellationToken);
        if (entity == null)
            throw new NotFoundException("فروشنده یافت نشد.", "SELLER_NOT_FOUND");

        // Phase 17 (Batch 113): فروشندهٔ پیش‌فرض فروشگاه قابل حذف نیست و تمام ۷ کلید خارجی Restrict بررسی می‌شوند.
        if (entity.IsStoreDefault)
            throw new ConflictException("فروشندهٔ پیش‌فرض فروشگاه قابل حذف نیست.", "DEFAULT_SELLER_CANNOT_DELETE");

        var hasListings = await _unitOfWork.Repository<SellerProduct>()
            .AnyAsync(l => l.SellerId == sellerId, cancellationToken);
        var hasWarehouses = await _unitOfWork.Repository<Warehouse>()
            .AnyAsync(w => w.SellerId == sellerId, cancellationToken);
        var bankRepo = _unitOfWork.Repository<SellerBankAccount>();
        var hasBankAccount = bankRepo is not null && await bankRepo.AnyAsync(b => b.SellerId == sellerId, cancellationToken);
        var groupRepo = _unitOfWork.Repository<OrderSellerGroup>();
        var hasOrderGroups = groupRepo is not null && await groupRepo.AnyAsync(g => g.SellerId == sellerId, cancellationToken);
        var payoutRepo = _unitOfWork.Repository<SellerPayout>();
        var hasPayouts = payoutRepo is not null && await payoutRepo.AnyAsync(p => p.SellerId == sellerId, cancellationToken);
        var debtRepo = _unitOfWork.Repository<SellerDebt>();
        var hasDebts = debtRepo is not null && await debtRepo.AnyAsync(d => d.SellerId == sellerId, cancellationToken);
        var reviewRepo = _unitOfWork.Repository<SellerReview>();
        var hasReviews = reviewRepo is not null && await reviewRepo.AnyAsync(r => r.SellerId == sellerId, cancellationToken);

        if (hasListings || hasWarehouses || hasBankAccount || hasOrderGroups || hasPayouts || hasDebts || hasReviews)
            throw new ConflictException(
                "این فروشنده دارای سوابق وابسته (پیشنهاد فروش، انبار، حساب بانکی، سفارش، تسویه، بدهی یا دیدگاه) است و قابل حذف نیست؛ ابتدا آن را غیرفعال کنید.",
                "SELLER_HAS_DEPENDENCIES");

        _unitOfWork.Repository<Seller>().Delete(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Seller {SellerId} deleted", sellerId);
    }

    // ---------------- Batch 50 (CEO-03): KYC و حساب بانکی ----------------

    /// <summary>
    /// ارسال مدارک KYC و حساب بانکی توسط فروشنده. فقط در وضعیت‌های NotSubmitted، Rejected و
    /// ApprovedLegacy (فروشندهٔ قدیمی که باید پیش از تسویه شبا ثبت کند) پذیرفته می‌شود.
    /// شمارهٔ تلفن با همان نرمال‌ساز مشترک و شبا با رقم کنترل mod-97 بررسی می‌شود.
    /// </summary>
    public async Task<SellerDto> SubmitKycAsync(int userId, SubmitSellerKycDto dto, CancellationToken cancellationToken = default)
    {
        var seller = await _unitOfWork.Repository<Seller>()
            .FirstOrDefaultAsync(new Spec<Seller>()
                .Where(s => s.UserId == userId)
                .Include(s => s.BankAccount)
                .AsTracking(), cancellationToken);

        if (seller is null)
            throw new NotFoundException("برای این کاربر فروشگاهی ثبت نشده است.", "SELLER_NOT_FOUND");

        if (seller.KycStatus == SellerKycStatus.Pending)
            throw new ConflictException("مدارک احراز هویت شما در حال بررسی است.", "SELLER_KYC_ALREADY_PENDING");

        if (seller.KycStatus is SellerKycStatus.Approved or SellerKycStatus.Suspended)
            throw new ConflictException("وضعیت احراز هویت این فروشنده اجازهٔ ارسال دوباره نمی‌دهد.", "SELLER_KYC_INVALID_STATE");

        if (!IranianPhoneNumber.TryNormalize(dto.BusinessPhone, out var phone))
            throw new UnprocessableEntityException(IranianPhoneNumber.ErrorMessage, IranianPhoneNumber.InvalidErrorCode);

        if (!IranianSheba.TryNormalize(dto.Sheba, out var sheba) || !IranianSheba.IsValid(sheba))
            throw new UnprocessableEntityException("شماره شبا معتبر نیست (IR و ۲۴ رقم با رقم کنترل درست).", "INVALID_SHEBA");

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        seller.LegalType = dto.LegalType;
        seller.NationalId = string.IsNullOrWhiteSpace(dto.NationalId) ? null : dto.NationalId.Trim();
        seller.CompanyId = string.IsNullOrWhiteSpace(dto.CompanyId) ? null : dto.CompanyId.Trim();
        seller.EconomicCode = string.IsNullOrWhiteSpace(dto.EconomicCode) ? null : dto.EconomicCode.Trim();
        seller.BusinessPhone = phone;

        var holderName = dto.BankAccountHolderName.Trim();
        if (seller.BankAccount is null)
        {
            seller.BankAccount = new SellerBankAccount
            {
                SellerId = seller.SellerId,
                Sheba = sheba,
                HolderName = holderName
            };
            await _unitOfWork.Repository<SellerBankAccount>().AddAsync(seller.BankAccount, cancellationToken);
        }
        else
        {
            seller.BankAccount.ChangeDetails(sheba, holderName);
            _unitOfWork.Repository<SellerBankAccount>().Update(seller.BankAccount);
        }

        seller.KycStatus = SellerKycStatus.Pending;
        seller.KycSubmittedAtUtc = now;
        seller.KycReviewedAtUtc = null;
        seller.KycReviewedByUserId = null;
        seller.KycReviewNote = null;

        _unitOfWork.Repository<Seller>().Update(seller);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Seller {SellerId} submitted KYC documents", seller.SellerId);

        return _mapper.Map<SellerDto>(seller);
    }

    /// <summary>
    /// تأیید KYC توسط ادمین. حساب بانکی الزامی است و همان لحظه وارسی می‌شود؛ فروشگاه Approved و فعال می‌شود.
    /// </summary>
    public Task<SellerDto> ApproveKycAsync(int sellerId, SellerKycDecisionDto dto, CancellationToken cancellationToken = default)
        => DecideKycAsync(sellerId, SellerKycStatus.Approved, dto, cancellationToken);

    /// <summary>رد KYC با دلیل الزامی؛ فروشگاه Rejected و پیشنهادهای فعالش غیرفعال می‌شوند.</summary>
    public Task<SellerDto> RejectKycAsync(int sellerId, SellerKycDecisionDto dto, CancellationToken cancellationToken = default)
        => DecideKycAsync(sellerId, SellerKycStatus.Rejected, dto, cancellationToken);

    /// <summary>تعلیق KYC با دلیل الزامی؛ فروشگاه Suspended و پیشنهادهای فعالش غیرفعال می‌شوند.</summary>
    public Task<SellerDto> SuspendKycAsync(int sellerId, SellerKycDecisionDto dto, CancellationToken cancellationToken = default)
        => DecideKycAsync(sellerId, SellerKycStatus.Suspended, dto, cancellationToken);

    private async Task<SellerDto> DecideKycAsync(
        int sellerId,
        SellerKycStatus decision,
        SellerKycDecisionDto dto,
        CancellationToken cancellationToken)
    {
        var seller = await _unitOfWork.Repository<Seller>()
            .FirstOrDefaultAsync(new Spec<Seller>()
                .Where(s => s.SellerId == sellerId)
                .Include(s => s.BankAccount)
                .AsTracking(), cancellationToken);

        if (seller is null)
            throw new NotFoundException("فروشنده یافت نشد.", "SELLER_NOT_FOUND");

        if (decision == SellerKycStatus.Approved || decision == SellerKycStatus.Rejected)
        {
            if (seller.KycStatus != SellerKycStatus.Pending)
                throw new ConflictException("این فروشنده درخواست KYC در انتظار بررسی ندارد.", "SELLER_KYC_INVALID_STATE");
        }
        else if (decision == SellerKycStatus.Suspended &&
                 seller.KycStatus is not (SellerKycStatus.Pending or SellerKycStatus.Approved or SellerKycStatus.ApprovedLegacy))
        {
            throw new ConflictException("وضعیت فعلی اجازهٔ تعلیق ندارد.", "SELLER_KYC_INVALID_STATE");
        }

        if (decision != SellerKycStatus.Approved && string.IsNullOrWhiteSpace(dto.Reason))
            throw new UnprocessableEntityException("دلیل رد یا تعلیق الزامی است.", "KYC_REASON_REQUIRED");

        if (decision == SellerKycStatus.Approved)
        {
            if (seller.BankAccount is null)
                throw new ConflictException("برای تأیید KYC، فروشنده باید حساب بانکی ثبت کند.", ErrorCodes.SellerBankAccountRequired.Code);

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            seller.BankAccount.Verify(now);
            _unitOfWork.Repository<SellerBankAccount>().Update(seller.BankAccount);

            seller.KycStatus = SellerKycStatus.Approved;
            seller.Status = SellerStatus.Approved;
            seller.IsActive = true;
        }
        else
        {
            seller.KycStatus = decision;
            seller.Status = decision == SellerKycStatus.Rejected ? SellerStatus.Rejected : SellerStatus.Suspended;
            await DeactivateActiveListingsAsync(sellerId, cancellationToken);
        }

        seller.KycReviewedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        seller.KycReviewedByUserId = _currentUserService?.TryGetCurrentUserId();
        seller.KycReviewNote = string.IsNullOrWhiteSpace(dto.Reason) ? null : dto.Reason.Trim();

        _unitOfWork.Repository<Seller>().Update(seller);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await ProductCacheInvalidator.InvalidateAllAsync(_cacheService, cancellationToken);

        _logger.LogInformation("Seller {SellerId} KYC decision {Decision}", sellerId, decision);

        return _mapper.Map<SellerDto>(seller);
    }

    private async Task DeactivateActiveListingsAsync(int sellerId, CancellationToken cancellationToken)
    {
        var activeListings = await _unitOfWork.Repository<SellerProduct>()
            .ListAsync(new Spec<SellerProduct>()
                .Where(l => l.SellerId == sellerId && l.Status == SellerProductStatus.Active)
                .AsTracking(), cancellationToken);

        foreach (var listing in activeListings)
        {
            listing.Status = SellerProductStatus.Inactive;
            _unitOfWork.Repository<SellerProduct>().Update(listing);
        }
    }

    private async Task LoadBankAccountAsync(Seller seller, CancellationToken cancellationToken)
    {
        seller.BankAccount = await _unitOfWork.Repository<SellerBankAccount>()
            .FirstOrDefaultAsync(new Spec<SellerBankAccount>().Where(b => b.SellerId == seller.SellerId), cancellationToken);
    }

    #endregion

    #region Listing

    public async Task<SellerProductDto> CreateListingAsync(CreateSellerProductDto dto, CancellationToken cancellationToken = default)
    {
        if (dto.Price <= 0)
            throw new BusinessException("قیمت باید بزرگ‌تر از صفر باشد.", "INVALID_PRICE");

        if (_currentUserService != null)
        {
            // Batch 57 (F-21): مدیریت فروشندگان با مجوز seller.manage، نه نام نقش.
            var isAdmin = await _currentUserService.HasPermissionAsync(PermissionCodes.SellerManage, cancellationToken);

            var userId = _currentUserService.TryGetCurrentUserId();
            if (!isAdmin)
            {
                if (!userId.HasValue)
                    throw new UnauthorizedException("کاربر احراز هویت نشده است.", "UNAUTHENTICATED");

                var currentSeller = await _unitOfWork.Repository<Seller>()
                    .FirstOrDefaultAsync(new Spec<Seller>().Where(s => s.UserId == userId.Value), cancellationToken);

                if (currentSeller == null)
                    throw new ForbiddenException("کاربر جاری فروشنده نیست.", "NOT_A_SELLER");

                if (dto.SellerId != 0 && dto.SellerId != currentSeller.SellerId)
                    throw new ForbiddenException("شما مجاز به ایجاد پیشنهاد فروش برای فروشنده دیگر نیستید.", "SELLER_FORBIDDEN");

                dto.SellerId = currentSeller.SellerId;
            }
        }

        var seller = await _unitOfWork.Repository<Seller>().GetByIdAsync(dto.SellerId, cancellationToken);
        if (seller == null)
            throw new NotFoundException("فروشنده یافت نشد.", "SELLER_NOT_FOUND");

        if (seller.Status != SellerStatus.Approved || !seller.IsActive)
            throw new ConflictException("فروشنده تأیید نشده است و نمی‌تواند پیشنهاد فروش بسازد.", "SELLER_NOT_APPROVED");

        // Phase 6 / Batch 113: پیشنهاد فروش فقط روی واریانت و محصول فعال مجاز است.
        var variant = await _unitOfWork.Repository<ProductVariant>().FirstOrDefaultAsync(
            new Spec<ProductVariant>().Where(v => v.VariantId == dto.VariantId).Include(v => v.Product),
            cancellationToken)
            ?? await _unitOfWork.Repository<ProductVariant>().GetByIdAsync(dto.VariantId, cancellationToken);
        if (variant == null)
            throw new NotFoundException("واریانت محصول یافت نشد.", "VARIANT_NOT_FOUND");

        if (!variant.IsActive || (variant.Product is not null && !variant.Product.IsActive))
            throw new ConflictException("این واریانت یا محصول غیرفعال است و قابل عرضه نیست.", "VARIANT_INACTIVE");

        var duplicate = await _unitOfWork.Repository<SellerProduct>()
            .AnyAsync(l => l.SellerId == dto.SellerId && l.VariantId == dto.VariantId, cancellationToken);
        if (duplicate)
            throw new ConflictException(
                "این فروشنده از قبل برای این واریانت پیشنهاد فروش دارد.", "LISTING_ALREADY_EXISTS");

        var entity = _mapper.Map<SellerProduct>(dto);

        await _unitOfWork.Repository<SellerProduct>().AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await ProductCacheInvalidator.InvalidateProductAsync(_cacheService, variant.ProductId, cancellationToken);

        _logger.LogInformation(
            "Listing {ListingId} created for seller {SellerId}, variant {VariantId}, product {ProductId}",
            entity.ListingId, entity.SellerId, variant.VariantId, variant.ProductId);

        var result = _mapper.Map<SellerProductDto>(entity);
        if (result is not null)
            result.ProductId = variant.ProductId;
        return result!;
    }

    public async Task<SellerProductDto> GetListingAsync(int listingId, CancellationToken cancellationToken = default)
    {
        var entity = await _unitOfWork.Repository<SellerProduct>()
            .Query()
            .AsNoTracking()
            .Include(l => l.Seller)
            .Include(l => l.Variant)
            .ThenInclude(v => v.Product)
            .FirstOrDefaultAsync(l => l.ListingId == listingId, cancellationToken);
        if (entity == null)
            throw new NotFoundException("پیشنهاد فروش یافت نشد.", "LISTING_NOT_FOUND");

        // Phase 17 (Batch 116): جلوگیری از افشای لیستینگ غیرفعال یا متعلق به فروشنده/محصول/واریانت غیرفعال برای کاربر ناشناس یا غیرمالک.
        var isPubliclyVisible = entity.Status == SellerProductStatus.Active
            && entity.Seller is { Status: SellerStatus.Approved, IsActive: true }
            && entity.Variant is { IsActive: true, Product.IsActive: true };

        if (!isPubliclyVisible)
        {
            var canView = false;
            if (_currentUserService is not null)
            {
                if (await _currentUserService.HasPermissionAsync(PermissionCodes.SellerManage, cancellationToken))
                {
                    canView = true;
                }
                else
                {
                    var currentUserId = _currentUserService.TryGetCurrentUserId();
                    canView = currentUserId.HasValue && entity.Seller?.UserId == currentUserId.Value;
                }
            }

            if (!canView)
                throw new NotFoundException("پیشنهاد فروش یافت نشد.", "LISTING_NOT_FOUND");
        }

        return _mapper.Map<SellerProductDto>(entity);
    }

    public async Task<PagedResult<SellerProductDto>> GetListingsAsync(int? sellerId = null, int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default)
    {
        (pageNumber, pageSize) = NormalizePage(pageNumber, pageSize);

        // Batch 59 / Phase 17 (Batch 116): این endpoint ناشناس است؛ فقط پیشنهادهای فعال از فروشنده، واریانت و محصول فعال دیده می‌شوند.
        var spec = new Spec<SellerProduct>()
            .Where(l => l.Status == SellerProductStatus.Active
                        && l.Seller.Status == SellerStatus.Approved
                        && l.Seller.IsActive
                        && l.Variant.IsActive
                        && l.Variant.Product.IsActive)
            .OrderBy(l => l.ListingId);
        if (sellerId.HasValue)
            spec = spec.Where(l => l.SellerId == sellerId.Value);

        var repository = _unitOfWork.Repository<SellerProduct>();
        var total = await repository.CountAsync(spec, cancellationToken);
        var rows = await repository.ListAsync(spec.ApplyPaging((pageNumber - 1) * pageSize, pageSize), cancellationToken);

        return new PagedResult<SellerProductDto>
        {
            Items = rows.Select(l => _mapper.Map<SellerProductDto>(l)).ToList(),
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total
        };
    }

    private static (int PageNumber, int PageSize) NormalizePage(int pageNumber, int pageSize)
        => (Math.Max(1, pageNumber), Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, 100));

    public async Task<IReadOnlyList<VariantListingDto>> GetListingsByVariantIdAsync(int variantId, CancellationToken cancellationToken = default)
    {
        // Batch 6 (F-15) / Phase 17 (Batch 116): فقط پیشنهادهای فعال فروشندهٔ تأییدشده و فعال روی واریانت/محصول فعال.
        var spec = new Spec<SellerProduct>()
            .Where(l => l.VariantId == variantId
                        && l.Status == SellerProductStatus.Active
                        && l.Seller.Status == SellerStatus.Approved
                        && l.Seller.IsActive
                        && l.Variant.IsActive
                        && l.Variant.Product.IsActive)
            .Include(l => l.Seller)
            .Include(l => l.Inventories);

        var rows = await _unitOfWork.Repository<SellerProduct>().ListAsync(spec, cancellationToken);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        return rows
            .Select(l =>
            {
                var hasActiveSale = l.CompareAtPrice.HasValue
                    && l.CompareAtPrice.Value > l.Price
                    && (!l.SaleStartsAtUtc.HasValue || l.SaleStartsAtUtc.Value <= now)
                    && (!l.SaleEndsAtUtc.HasValue || l.SaleEndsAtUtc.Value >= now);
                return new VariantListingDto
                {
                    ListingId = l.ListingId,
                    SellerId = l.SellerId,
                    SellerStoreName = l.Seller?.StoreName ?? string.Empty,
                    Price = l.Price,
                    CompareAtPrice = l.CompareAtPrice,
                    DiscountPercent = hasActiveSale
                        ? Math.Clamp((int)Math.Round((double)((l.CompareAtPrice!.Value - l.Price) / l.CompareAtPrice.Value * 100m)), 1, 99)
                        : null,
                    SaleStartsAtUtc = l.SaleStartsAtUtc,
                    SaleEndsAtUtc = l.SaleEndsAtUtc,
                    AvailableQuantity = l.Inventories.Where(inv => inv.IsActive).Sum(inv => inv.Quantity)
                };
            })
            .Where(l => l.AvailableQuantity > 0)
            .OrderBy(l => l.Price)
            .ToList();
    }

    public async Task<SellerProductDto> UpdateListingAsync(int sellerId, int listingId, UpdateSellerProductDto dto, CancellationToken cancellationToken = default)
    {
        if (dto.Price <= 0)
            throw new BusinessException("قیمت باید بزرگ‌تر از صفر باشد.", "INVALID_PRICE");

        var entity = await _unitOfWork.Repository<SellerProduct>().GetByIdAsync(listingId, cancellationToken);
        if (entity == null)
            throw new NotFoundException("پیشنهاد فروش یافت نشد.", "LISTING_NOT_FOUND");

        if (entity.SellerId != sellerId)
            throw new ForbiddenException("شما مجاز به ویرایش این پیشنهاد فروش نیستید.", "LISTING_FORBIDDEN");

        // Phase 17 (Batch 113): جلوگیری از فعال‌سازی لیستینگ روی محصول/واریانت حذف‌شده یا توسط فروشندهٔ غیرفعال/معلق.
        var sellerRepo = _unitOfWork.Repository<Seller>();
        if (sellerRepo is not null)
        {
            var seller = await sellerRepo.GetByIdAsync(sellerId, cancellationToken);
            if (seller is not null && (!seller.IsActive || seller.Status != SellerStatus.Approved))
                throw new ConflictException("فروشنده غیرفعال یا تأییدنشده است و نمی‌تواند پیشنهاد فروش را ویرایش کند.", "SELLER_NOT_APPROVED");
        }

        if (dto.Status == SellerProductStatus.Active)
        {
            var variantRepo = _unitOfWork.Repository<ProductVariant>();
            if (variantRepo is not null)
            {
                var variant = await variantRepo.FirstOrDefaultAsync(
                    new Spec<ProductVariant>().Where(v => v.VariantId == entity.VariantId).Include(v => v.Product),
                    cancellationToken);
                if (variant is not null && (!variant.IsActive || (variant.Product is not null && !variant.Product.IsActive)))
                    throw new ConflictException("این محصول یا واریانت غیرفعال است و پیشنهاد فروش آن قابل فعال‌سازی نیست.", "VARIANT_INACTIVE");
            }
        }

        _mapper.Map(dto, entity);

        _unitOfWork.Repository<SellerProduct>().Update(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await InvalidateListingProductCacheAsync(entity.VariantId, cancellationToken);

        _logger.LogInformation("Listing {ListingId} updated", listingId);

        return _mapper.Map<SellerProductDto>(entity);
    }

    public async Task<bool> DeleteListingAsync(int sellerId, int listingId, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Deleting listing {ListingId} for seller {SellerId}", listingId, sellerId);

        // Phase 17 (Batch 113): بررسی وجود و مالکیت پیش از بازکردن تراکنش (حذف نشت تراکنش روی null).
        var listing = await _unitOfWork.Repository<SellerProduct>().GetByIdAsync(listingId, cancellationToken);
        if (listing == null)
            return false;

        if (listing.SellerId != sellerId)
            throw new ForbiddenException("شما مجاز به حذف این پیشنهاد فروش نیستید.", "LISTING_FORBIDDEN");

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var orderItemRepo = _unitOfWork.Repository<OrderItem>();
            var hasActiveOrders = orderItemRepo is not null
                && await orderItemRepo.AnyAsync(oi => oi.ListingId == listingId, cancellationToken);

            var cartItemRepo = _unitOfWork.Repository<CartItem>();
            var hasCartItems = cartItemRepo is not null
                && await cartItemRepo.AnyAsync(ci => ci.ListingId == listingId, cancellationToken);

            var inventoryRepo = _unitOfWork.Repository<Inventory>();
            var hasPositiveStock = inventoryRepo is not null
                && await inventoryRepo.AnyAsync(i => i.ListingId == listingId && i.Quantity > 0m, cancellationToken);

            if (hasActiveOrders || hasCartItems || hasPositiveStock)
            {
                // حذف نرم برای جلوگیری از خطای 500 سبد خرید یا از بین رفتن بی‌صدای موجودی انبار/سابقه سفارش.
                listing.Status = SellerProductStatus.Inactive;
                _unitOfWork.Repository<SellerProduct>().Update(listing);
                _logger.LogInformation(
                    "Listing {ListingId} has orders/carts/stock; marked as Inactive instead of hard delete",
                    listingId);
            }
            else
            {
                if (inventoryRepo is not null)
                {
                    var zeroInventories = await inventoryRepo.ListAsync(
                        new Spec<Inventory>().Where(i => i.ListingId == listingId).AsTracking(),
                        cancellationToken);
                    foreach (var inv in zeroInventories)
                        inventoryRepo.Delete(inv);
                }

                var tierRepo = _unitOfWork.Repository<SellerProductPriceTier>();
                if (tierRepo is not null)
                {
                    var tiers = await tierRepo.ListAsync(
                        new Spec<SellerProductPriceTier>().Where(t => t.ListingId == listingId).AsTracking(),
                        cancellationToken);
                    foreach (var tier in tiers)
                        tierRepo.Delete(tier);
                }

                _unitOfWork.Repository<SellerProduct>().Delete(listing);
                _logger.LogInformation("Listing {ListingId} deleted", listingId);
            }

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);
            await InvalidateListingProductCacheAsync(listing.VariantId, cancellationToken);

            return true;
        }
        catch (AppException)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw;
        }
        catch (Exception ex)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            _logger.LogError(ex, "Failed to delete listing {ListingId} for seller {SellerId}", listingId, sellerId);
            throw;
        }
    }

    public async Task<SellerProductDto?> UpdateListingPriceAsync(int sellerId, int listingId, decimal newPrice, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Updating price for listing {ListingId} for seller {SellerId}", listingId, sellerId);

        if (newPrice <= 0)
            throw new BusinessException("قیمت باید بزرگ‌تر از صفر باشد.", "INVALID_PRICE");

        var listing = await _unitOfWork.Repository<SellerProduct>().GetByIdAsync(listingId, cancellationToken);
        if (listing == null)
            return null;

        if (listing.SellerId != sellerId)
            throw new ForbiddenException("شما مجاز به تغییر قیمت این پیشنهاد فروش نیستید.", "LISTING_FORBIDDEN");

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            listing.Price = newPrice;
            _unitOfWork.Repository<SellerProduct>().Update(listing);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);
            await InvalidateListingProductCacheAsync(listing.VariantId, cancellationToken);

            _logger.LogInformation("Listing {ListingId} price updated to {Price}", listingId, newPrice);

            return _mapper.Map<SellerProductDto>(listing);
        }
        catch (DbUpdateConcurrencyException)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw new ConflictException("تغییرات هم‌زمان رخ داده است. لطفاً دوباره تلاش کنید.", "CONCURRENCY_CONFLICT");
        }
        catch (AppException)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw;
        }
        catch (Exception ex)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            _logger.LogError(ex, "Failed to update price for listing {ListingId} for seller {SellerId}", listingId, sellerId);
            throw;
        }
    }

    private async Task InvalidateListingProductCacheAsync(int variantId, CancellationToken cancellationToken)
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

    #endregion
}