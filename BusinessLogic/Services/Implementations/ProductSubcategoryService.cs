using Application.Common.Queries;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using AutoMapper;
using BusinessLogic.DTOs.ProductSubcategory;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using BusinessLogic.Specifications.ProductSubcategories;
using Microsoft.Extensions.Logging;

namespace BusinessLogic.Services.Implementations;

public sealed class ProductSubcategoryService : IProductSubcategoryService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMapper _mapper;
    private readonly ICurrentUserService _currentUserService;
    private readonly ILogger<ProductSubcategoryService> _logger;
    private readonly ICacheService? _cacheService;
    private readonly TimeProvider _timeProvider;

    public ProductSubcategoryService(
        IUnitOfWork unitOfWork,
        IMapper mapper,
        ICurrentUserService currentUserService,
        ILogger<ProductSubcategoryService> logger,
        ICacheService? cacheService = null,
        TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _mapper = mapper;
        _currentUserService = currentUserService;
        _logger = logger;
        _cacheService = cacheService;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    #region GetByQueryAsync

    public async Task<PagedResult<ProductSubcategoryDto>> GetByQueryAsync(
        QueryContract<ProductSubcategory> query,
        CancellationToken cancellationToken = default)
    {
        var cacheKey = query.ToCacheKey("subcategories");
        if (_cacheService != null)
        {
            var cached = await _cacheService.GetAsync<PagedResult<ProductSubcategoryDto>>(cacheKey, cancellationToken);
            if (cached != null)
                return cached;
        }

        var spec = query.ToSpec();
        var projection = ProductSubcategoryQueryConfig.Projection;
        var items = await _unitOfWork.Repository<ProductSubcategory>()
            .ListAsync(spec, projection, cancellationToken);
        var totalCount = await _unitOfWork.Repository<ProductSubcategory>()
            .CountAsync(spec, cancellationToken);

        int pageNumber, pageSize;
        if (query.Skip.HasValue || query.Take.HasValue)
        {
            pageSize = query.Take ?? 20;
            var skip = query.Skip ?? 0;
            pageNumber = skip / pageSize + 1;
        }
        else
        {
            pageNumber = query.Page ?? 1;
            pageSize = query.Size ?? 20;
        }

        var result = new PagedResult<ProductSubcategoryDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageNumber = pageNumber,
            PageSize = pageSize
        };

        if (_cacheService != null)
            await _cacheService.SetAsync(cacheKey, result, TimeSpan.FromHours(1), cancellationToken);

        return result;
    }

    #endregion

    #region GetByIdAsync

    public async Task<ProductSubcategoryDto?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        var cacheKey = $"subcategories:{id}";
        if (_cacheService != null)
        {
            var cached = await _cacheService.GetAsync<ProductSubcategoryDto>(cacheKey, cancellationToken);
            if (cached != null)
                return cached;
        }

        var spec = new Spec<ProductSubcategory>()
            .Where(ps => ps.SubcategoryId == id)
            .Where(ps => ps.IsActive);

        var result = await _unitOfWork.Repository<ProductSubcategory>()
            .FirstOrDefaultAsync(spec, ProductSubcategoryQueryConfig.Projection, cancellationToken);

        if (_cacheService != null && result != null)
            await _cacheService.SetAsync(cacheKey, result, TimeSpan.FromHours(1), cancellationToken);

        return result;
    }

    #endregion

    #region GetCountByCategoryIdAsync

    public async Task<int> GetCountByCategoryIdAsync(int categoryId, CancellationToken cancellationToken = default)
    {
        var spec = new Spec<ProductSubcategory>()
            .Where(ps => ps.CategoryId == categoryId)
            .Where(ps => ps.IsActive);

        return await _unitOfWork.Repository<ProductSubcategory>().CountAsync(spec, cancellationToken);
    }

    #endregion

    #region CreateAsync

    public async Task<ProductSubcategoryDto> CreateAsync(CreateProductSubcategoryDto dto, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Creating product subcategory: {SubcategoryName}", dto.SubcategoryName);
        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            await ValidateCreationAsync(dto, cancellationToken);
            var entity = _mapper.Map<ProductSubcategory>(dto);
            entity.CreatedOn = _timeProvider.GetUtcNow().UtcDateTime;
            entity.CreatedById = _currentUserService.GetCurrentUserId();

            await _unitOfWork.Repository<ProductSubcategory>().AddAsync(entity, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);

            _logger.LogInformation("Product subcategory created with ID: {Id}", entity.SubcategoryId);
            return await GetByIdAsync(entity.SubcategoryId, cancellationToken)
                   ?? throw new InvalidOperationException("رکورد ایجادشده پس از ذخیره قابل بازیابی نبود.");
        }
        catch (AppException)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw;
        }
        catch (Exception ex)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            _logger.LogError(ex, "Failed to create product subcategory: {SubcategoryName}", dto.SubcategoryName);
            throw;
        }
    }

    #endregion

    #region UpdateAsync

    public async Task<ProductSubcategoryDto> UpdateAsync(UpdateProductSubcategoryDto dto, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Updating product subcategory ID: {Id}", dto.SubcategoryId);
        var entity = await _unitOfWork.Repository<ProductSubcategory>().GetByIdAsync(dto.SubcategoryId, cancellationToken);
        if (entity == null || !entity.IsActive)
            throw new NotFoundException("زیردسته‌بندی یافت نشد.", "SUBCATEGORY_NOT_FOUND");

        _mapper.Map(dto, entity);
        _unitOfWork.Repository<ProductSubcategory>().Update(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        if (_cacheService != null)
            await _cacheService.RemoveAsync($"subcategories:{dto.SubcategoryId}", cancellationToken);

        _logger.LogInformation("Product subcategory updated: {Id}", dto.SubcategoryId);
        return await GetByIdAsync(entity.SubcategoryId, cancellationToken)
               ?? throw new InvalidOperationException("رکورد ایجادشده پس از ذخیره قابل بازیابی نبود.");
    }

    #endregion

    #region DeleteAsync

    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Deleting product subcategory ID: {Id}", id);
        var entity = await _unitOfWork.Repository<ProductSubcategory>().GetByIdAsync(id, cancellationToken);
        if (entity == null || !entity.IsActive)
            return false;

        var productRepo = _unitOfWork.Repository<Product>();
        if (productRepo != null && await productRepo.AnyAsync(p => p.SubcategoryId == id, cancellationToken))
            throw new ConflictException("این زیردسته‌بندی دارای محصول است و قابل حذف نیست.", "SUBCATEGORY_HAS_PRODUCTS");

        _unitOfWork.Repository<ProductSubcategory>().Delete(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        if (_cacheService != null)
            await _cacheService.RemoveAsync($"subcategories:{id}", cancellationToken);

        _logger.LogInformation("Product subcategory deleted: {Id}", id);
        return true;
    }

    #endregion

    #region ExistsAsync

    public async Task<bool> ExistsAsync(int id, CancellationToken cancellationToken = default)
    {
        var spec = new Spec<ProductSubcategory>()
            .Where(ps => ps.SubcategoryId == id)
            .Where(ps => ps.IsActive);
        return await _unitOfWork.Repository<ProductSubcategory>().AnyAsync(spec, cancellationToken);
    }

    #endregion

    #region Validation

    private async Task ValidateCreationAsync(CreateProductSubcategoryDto dto, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(dto.SubcategoryName))
            throw new BusinessException("نام زیردسته‌بندی الزامی است.", "SUBCATEGORY_NAME_REQUIRED");

        var exists = await _unitOfWork.Repository<ProductSubcategory>()
            .AnyAsync(ps => ps.SubcategoryName == dto.SubcategoryName, cancellationToken);
        if (exists)
            throw new ConflictException("زیردسته‌بندی با این نام قبلاً ثبت شده است.", "SUBCATEGORY_NAME_DUPLICATE");

        var categoryExists = await _unitOfWork.Repository<ProductCategory>()
            .AnyAsync(pc => pc.CategoryId == dto.CategoryId, cancellationToken);
        if (!categoryExists)
            throw new NotFoundException("دسته‌بندی والد وجود ندارد.", "PARENT_CATEGORY_NOT_FOUND");
    }

    #endregion
}