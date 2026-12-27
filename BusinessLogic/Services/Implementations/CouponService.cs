using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using AutoMapper;
using BusinessLogic.DTOs.Coupon;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BusinessLogic.Services.Implementations;

public sealed class CouponService : ICouponService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMapper _mapper;

    public CouponService(IUnitOfWork unitOfWork, IMapper mapper)
    {
        _unitOfWork = unitOfWork;
        _mapper = mapper;
    }

    public async Task<PagedResult<CouponDto>> GetAllAsync(int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default)
    {
        (pageNumber, pageSize) = (Math.Max(1, pageNumber), Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, 100));

        var spec = new Spec<Coupon>().OrderBy(c => c.Code);
        var repository = _unitOfWork.Repository<Coupon>();
        var total = await repository.CountAsync(spec, cancellationToken);
        var coupons = await repository.ListAsync(spec.ApplyPaging((pageNumber - 1) * pageSize, pageSize), cancellationToken);

        return new PagedResult<CouponDto>
        {
            Items = coupons.Select(c => _mapper.Map<CouponDto>(c)).ToList(),
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total
        };
    }

    public async Task<CouponDto?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        var coupon = await _unitOfWork.Repository<Coupon>().GetByIdAsync(id, cancellationToken);
        return coupon == null ? null : _mapper.Map<CouponDto>(coupon);
    }

    public async Task<CouponDto?> GetByCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        var coupon = await _unitOfWork.Repository<Coupon>()
            .FirstOrDefaultAsync(new Spec<Coupon>().Where(c => c.Code == code.ToUpperInvariant().Trim()), cancellationToken);
        return coupon == null ? null : _mapper.Map<CouponDto>(coupon);
    }

    public async Task<CouponDto> CreateAsync(CreateCouponDto dto, CancellationToken cancellationToken = default)
    {
        var normalizedCode = dto.Code.ToUpperInvariant().Trim();
        var exists = await _unitOfWork.Repository<Coupon>()
            .AnyAsync(new Spec<Coupon>().Where(c => c.Code == normalizedCode), cancellationToken);

        if (exists)
            throw new ConflictException("کد تخفیف تکراری است.", "COUPON_CODE_DUPLICATE");

        await ValidateTargetsAsync(dto.CategoryId, dto.BrandId, dto.ProductId, cancellationToken);

        var entity = _mapper.Map<Coupon>(dto);
        entity.Code = normalizedCode;
        await _unitOfWork.Repository<Coupon>().AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return _mapper.Map<CouponDto>(entity);
    }

    public async Task<CouponDto?> UpdateAsync(int id, UpdateCouponDto dto, CancellationToken cancellationToken = default)
    {
        var entity = await _unitOfWork.Repository<Coupon>().GetByIdAsync(id, cancellationToken);
        if (entity == null)
            return null;

        var normalizedCode = dto.Code.ToUpperInvariant().Trim();
        var exists = await _unitOfWork.Repository<Coupon>()
            .AnyAsync(new Spec<Coupon>().Where(c => c.Code == normalizedCode && c.CouponId != id), cancellationToken);

        if (exists)
            throw new ConflictException("کد تخفیف تکراری است.", "COUPON_CODE_DUPLICATE");

        await ValidateTargetsAsync(dto.CategoryId, dto.BrandId, dto.ProductId, cancellationToken);

        _mapper.Map(dto, entity);
        entity.Code = normalizedCode;
        _unitOfWork.Repository<Coupon>().Update(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return _mapper.Map<CouponDto>(entity);
    }

    private async Task ValidateTargetsAsync(int? categoryId, int? brandId, int? productId, CancellationToken cancellationToken)
    {
        if (categoryId.HasValue && !await _unitOfWork.Repository<ProductCategory>().AnyAsync(c => c.CategoryId == categoryId.Value, cancellationToken))
            throw new NotFoundException("دسته‌بندی هدف کوپن یافت نشد.", "CATEGORY_NOT_FOUND");

        if (brandId.HasValue && !await _unitOfWork.Repository<Brand>().AnyAsync(b => b.BrandId == brandId.Value, cancellationToken))
            throw new NotFoundException("برند هدف کوپن یافت نشد.", "BRAND_NOT_FOUND");

        if (productId.HasValue && !await _unitOfWork.Repository<Product>().AnyAsync(p => p.ProductId == productId.Value, cancellationToken))
            throw new NotFoundException("محصول هدف کوپن یافت نشد.", "PRODUCT_NOT_FOUND");
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var entity = await _unitOfWork.Repository<Coupon>().GetByIdAsync(id, cancellationToken);
        if (entity == null)
            return false;

        entity.IsActive = false;
        _unitOfWork.Repository<Coupon>().Update(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <inheritdoc />
    public async Task<PagedResult<CouponUsageDto>> GetUsageAsync(
        int couponId,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        (pageNumber, pageSize) = (Math.Max(1, pageNumber), Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, 100));

        if (!await _unitOfWork.Repository<Coupon>().AnyAsync(c => c.CouponId == couponId, cancellationToken))
            throw new NotFoundException("کد تخفیف یافت نشد.", "COUPON_NOT_FOUND");

        var query = _unitOfWork.Repository<Order>()
            .Query()
            .AsNoTracking()
            .Where(o => o.CouponId == couponId);

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(o => o.OrderDate)
            .ThenByDescending(o => o.OrderId)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(o => new CouponUsageDto
            {
                OrderId = o.OrderId,
                OrderNumber = o.OrderNumber,
                OrderDate = o.OrderDate,
                Status = o.Status,
                CustomerId = o.CustomerId,
                DiscountAmount = o.DiscountAmount,
                TotalAmount = o.TotalAmount
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<CouponUsageDto>
        {
            Items = items,
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total
        };
    }
}