using Application.Common.Constants;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using BusinessLogic.DTOs.Qa;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BusinessLogic.Services.Implementations;

/// <summary>Phase 17 (Batch 102) — پیاده‌سازی پرسش و پاسخ محصول با تشخیص خودکار پاسخ رسمی فروشگاه/فروشنده.</summary>
public sealed class ProductQaService : IProductQaService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUser;
    private readonly TimeProvider _timeProvider;

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    public ProductQaService(
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUser,
        TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<PagedResult<ProductQuestionDto>> GetPublicQuestionsAsync(
        int productId,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize, 1, 50);

        var baseQuery = _unitOfWork.Repository<ProductQuestion>()
            .Query()
            .AsNoTracking()
            .Where(q => q.ProductId == productId && q.Status == ReviewStatus.Approved);

        var totalCount = await baseQuery.CountAsync(cancellationToken);

        var items = await baseQuery
            .OrderByDescending(q => q.CreatedAtUtc)
            .ThenByDescending(q => q.ProductQuestionId)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(q => new ProductQuestionDto
            {
                ProductQuestionId = q.ProductQuestionId,
                ProductId = q.ProductId,
                ProductName = q.Product.Name,
                AuthorName = (q.User.FirstName + " " + q.User.LastName).Trim(),
                Body = q.Body,
                Status = q.Status,
                CreatedAtUtc = q.CreatedAtUtc,
                Answers = q.Answers
                    .Where(a => a.Status == ReviewStatus.Approved)
                    .OrderByDescending(a => a.IsOfficial)
                    .ThenByDescending(a => a.HelpfulCount)
                    .ThenBy(a => a.CreatedAtUtc)
                    .Select(a => new ProductAnswerDto
                    {
                        ProductAnswerId = a.ProductAnswerId,
                        ProductQuestionId = a.ProductQuestionId,
                        AuthorName = (a.User.FirstName + " " + a.User.LastName).Trim(),
                        Body = a.Body,
                        IsOfficial = a.IsOfficial,
                        Status = a.Status,
                        HelpfulCount = a.HelpfulCount,
                        CreatedAtUtc = a.CreatedAtUtc
                    })
                    .ToList()
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<ProductQuestionDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageNumber = pageNumber,
            PageSize = pageSize
        };
    }

    public async Task<ProductQuestionDto> AskQuestionAsync(
        int productId,
        int userId,
        CreateProductQuestionDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var product = await _unitOfWork.Repository<Product>()
            .Query()
            .AsNoTracking()
            .Where(p => p.ProductId == productId && p.IsActive)
            .Select(p => new { p.ProductId, p.Name })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("محصول یافت نشد.", "PRODUCT_NOT_FOUND");

        var isStaff = await _currentUser.HasPermissionAsync(PermissionCodes.CatalogProductsWrite, cancellationToken)
            || await _currentUser.HasPermissionAsync(PermissionCodes.AdminFull, cancellationToken);

        var entity = new ProductQuestion
        {
            ProductId = productId,
            UserId = userId,
            Body = dto.Body.Trim(),
            Status = isStaff ? ReviewStatus.Approved : ReviewStatus.Pending,
            CreatedAtUtc = UtcNow
        };

        await _unitOfWork.Repository<ProductQuestion>().AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var author = await ResolveAuthorNameAsync(userId, cancellationToken);
        return new ProductQuestionDto
        {
            ProductQuestionId = entity.ProductQuestionId,
            ProductId = entity.ProductId,
            ProductName = product.Name,
            AuthorName = author,
            Body = entity.Body,
            Status = entity.Status,
            CreatedAtUtc = entity.CreatedAtUtc
        };
    }

    public async Task<ProductAnswerDto> AnswerQuestionAsync(
        int questionId,
        int userId,
        CreateProductAnswerDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var question = await _unitOfWork.Repository<ProductQuestion>()
            .Query()
            .AsNoTracking()
            .Where(q => q.ProductQuestionId == questionId)
            .Select(q => new { q.ProductQuestionId, q.ProductId, q.Status })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("پرسش یافت نشد.", "QUESTION_NOT_FOUND");

        if (question.Status == ReviewStatus.Rejected)
            throw new ConflictException("امکان پاسخ به پرسش ردشده وجود ندارد.", "QUESTION_REJECTED");

        var isStaff = await _currentUser.HasPermissionAsync(PermissionCodes.CatalogProductsWrite, cancellationToken)
            || await _currentUser.HasPermissionAsync(PermissionCodes.AdminFull, cancellationToken);

        // Phase 17 (Batch 115): فقط فروشندهٔ تأییدشده‌ای که روی همین محصول پیشنهاد فروش دارد پاسخ رسمی ثبت می‌کند.
        var isOwningSeller = false;
        if (!isStaff)
        {
            var seller = await _unitOfWork.Repository<Seller>()
                .Query()
                .AsNoTracking()
                .Where(s => s.UserId == userId && s.IsActive && s.Status == SellerStatus.Approved)
                .Select(s => (int?)s.SellerId)
                .FirstOrDefaultAsync(cancellationToken);

            if (seller.HasValue)
            {
                isOwningSeller = await _unitOfWork.Repository<SellerProduct>()
                    .AnyAsync(l => l.SellerId == seller.Value && l.Variant.ProductId == question.ProductId, cancellationToken);
            }
        }

        var isOfficial = isStaff || isOwningSeller;

        var entity = new ProductAnswer
        {
            ProductQuestionId = questionId,
            UserId = userId,
            Body = dto.Body.Trim(),
            IsOfficial = isOfficial,
            Status = isOfficial ? ReviewStatus.Approved : ReviewStatus.Pending,
            CreatedAtUtc = UtcNow
        };

        await _unitOfWork.Repository<ProductAnswer>().AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var author = await ResolveAuthorNameAsync(userId, cancellationToken);
        return new ProductAnswerDto
        {
            ProductAnswerId = entity.ProductAnswerId,
            ProductQuestionId = entity.ProductQuestionId,
            AuthorName = author,
            Body = entity.Body,
            IsOfficial = entity.IsOfficial,
            Status = entity.Status,
            HelpfulCount = entity.HelpfulCount,
            CreatedAtUtc = entity.CreatedAtUtc
        };
    }

    public async Task<PagedResult<ProductQuestionDto>> GetAdminQuestionsAsync(
        ReviewStatus? status = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var baseQuery = _unitOfWork.Repository<ProductQuestion>().Query().AsNoTracking();
        if (status.HasValue)
            baseQuery = baseQuery.Where(q => q.Status == status.Value);

        var totalCount = await baseQuery.CountAsync(cancellationToken);

        var items = await baseQuery
            .OrderByDescending(q => q.CreatedAtUtc)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(q => new ProductQuestionDto
            {
                ProductQuestionId = q.ProductQuestionId,
                ProductId = q.ProductId,
                ProductName = q.Product.Name,
                AuthorName = (q.User.FirstName + " " + q.User.LastName).Trim(),
                Body = q.Body,
                Status = q.Status,
                CreatedAtUtc = q.CreatedAtUtc,
                Answers = q.Answers
                    .OrderByDescending(a => a.IsOfficial)
                    .ThenBy(a => a.CreatedAtUtc)
                    .Select(a => new ProductAnswerDto
                    {
                        ProductAnswerId = a.ProductAnswerId,
                        ProductQuestionId = a.ProductQuestionId,
                        AuthorName = (a.User.FirstName + " " + a.User.LastName).Trim(),
                        Body = a.Body,
                        IsOfficial = a.IsOfficial,
                        Status = a.Status,
                        HelpfulCount = a.HelpfulCount,
                        CreatedAtUtc = a.CreatedAtUtc
                    })
                    .ToList()
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<ProductQuestionDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageNumber = pageNumber,
            PageSize = pageSize
        };
    }

    public async Task<ProductQuestionDto?> ModerateQuestionAsync(
        int questionId,
        bool approved,
        CancellationToken cancellationToken = default)
    {
        var repo = _unitOfWork.Repository<ProductQuestion>();
        var entity = await repo.GetByIdAsync(questionId, cancellationToken);
        if (entity is null)
            return null;

        entity.Status = approved ? ReviewStatus.Approved : ReviewStatus.Rejected;
        repo.Update(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var productName = await _unitOfWork.Repository<Product>()
            .Query().AsNoTracking()
            .Where(p => p.ProductId == entity.ProductId)
            .Select(p => p.Name)
            .FirstOrDefaultAsync(cancellationToken) ?? string.Empty;

        return new ProductQuestionDto
        {
            ProductQuestionId = entity.ProductQuestionId,
            ProductId = entity.ProductId,
            ProductName = productName,
            AuthorName = await ResolveAuthorNameAsync(entity.UserId, cancellationToken),
            Body = entity.Body,
            Status = entity.Status,
            CreatedAtUtc = entity.CreatedAtUtc
        };
    }

    public async Task<ProductAnswerDto?> ModerateAnswerAsync(
        int answerId,
        bool approved,
        CancellationToken cancellationToken = default)
    {
        var repo = _unitOfWork.Repository<ProductAnswer>();
        var entity = await repo.GetByIdAsync(answerId, cancellationToken);
        if (entity is null)
            return null;

        entity.Status = approved ? ReviewStatus.Approved : ReviewStatus.Rejected;
        repo.Update(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new ProductAnswerDto
        {
            ProductAnswerId = entity.ProductAnswerId,
            ProductQuestionId = entity.ProductQuestionId,
            AuthorName = await ResolveAuthorNameAsync(entity.UserId, cancellationToken),
            Body = entity.Body,
            IsOfficial = entity.IsOfficial,
            Status = entity.Status,
            HelpfulCount = entity.HelpfulCount,
            CreatedAtUtc = entity.CreatedAtUtc
        };
    }

    public async Task<ProductAnswerDto?> MarkAnswerHelpfulAsync(
        int answerId,
        CancellationToken cancellationToken = default)
    {
        var repo = _unitOfWork.Repository<ProductAnswer>();
        var entity = await repo.GetByIdAsync(answerId, cancellationToken);
        if (entity is null || entity.Status != ReviewStatus.Approved)
            return null;

        entity.HelpfulCount++;
        repo.Update(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new ProductAnswerDto
        {
            ProductAnswerId = entity.ProductAnswerId,
            ProductQuestionId = entity.ProductQuestionId,
            AuthorName = await ResolveAuthorNameAsync(entity.UserId, cancellationToken),
            Body = entity.Body,
            IsOfficial = entity.IsOfficial,
            Status = entity.Status,
            HelpfulCount = entity.HelpfulCount,
            CreatedAtUtc = entity.CreatedAtUtc
        };
    }

    private async Task<string> ResolveAuthorNameAsync(int userId, CancellationToken cancellationToken)
    {
        var user = await _unitOfWork.Repository<User>()
            .Query().AsNoTracking()
            .Where(u => u.UserId == userId)
            .Select(u => new { u.FirstName, u.LastName })
            .FirstOrDefaultAsync(cancellationToken);

        return user is null ? "کاربر" : $"{user.FirstName} {user.LastName}".Trim();
    }
}