using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using AutoMapper;
using BusinessLogic.DTOs.Shipping;
using BusinessLogic.Services.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BusinessLogic.Services.Implementations;

public sealed class ShippingMethodService : IShippingMethodService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMapper _mapper;

    public ShippingMethodService(IUnitOfWork unitOfWork, IMapper mapper)
    {
        _unitOfWork = unitOfWork;
        _mapper = mapper;
    }

    public async Task<IReadOnlyList<ShippingMethodDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var spec = new Spec<ShippingMethod>().Where(s => s.IsActive);
        var methods = await _unitOfWork.Repository<ShippingMethod>().ListAsync(spec, cancellationToken);
        return methods.Select(m => _mapper.Map<ShippingMethodDto>(m)).ToList();
    }

    public async Task<ShippingMethodDto?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        var method = await _unitOfWork.Repository<ShippingMethod>().GetByIdAsync(id, cancellationToken);
        return method == null ? null : _mapper.Map<ShippingMethodDto>(method);
    }

    public async Task<ShippingMethodDto> CreateAsync(CreateShippingMethodDto dto, CancellationToken cancellationToken = default)
    {
        var exists = await _unitOfWork.Repository<ShippingMethod>()
            .AnyAsync(new Spec<ShippingMethod>().Where(s => s.Slug == dto.Slug), cancellationToken);

        if (exists)
            throw new ConflictException("روش ارسال با این شناسه (Slug) تکراری است.", "SHIPPING_METHOD_SLUG_DUPLICATE");

        var entity = _mapper.Map<ShippingMethod>(dto);
        await _unitOfWork.Repository<ShippingMethod>().AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return _mapper.Map<ShippingMethodDto>(entity);
    }

    public async Task<ShippingMethodDto?> UpdateAsync(int id, UpdateShippingMethodDto dto, CancellationToken cancellationToken = default)
    {
        var entity = await _unitOfWork.Repository<ShippingMethod>().GetByIdAsync(id, cancellationToken);
        if (entity == null)
            return null;

        _mapper.Map(dto, entity);
        _unitOfWork.Repository<ShippingMethod>().Update(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return _mapper.Map<ShippingMethodDto>(entity);
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var entity = await _unitOfWork.Repository<ShippingMethod>().GetByIdAsync(id, cancellationToken);
        if (entity == null)
            return false;

        entity.IsActive = false;
        _unitOfWork.Repository<ShippingMethod>().Update(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<ShippingMethodZoneDto>> GetZonesAsync(int shippingMethodId, CancellationToken cancellationToken = default)
    {
        if (!await _unitOfWork.Repository<ShippingMethod>().AnyAsync(m => m.ShippingMethodId == shippingMethodId, cancellationToken))
            throw new NotFoundException("روش ارسال یافت نشد.", "SHIPPING_METHOD_NOT_FOUND");

        var zones = await _unitOfWork.Repository<ShippingMethodZone>()
            .ListAsync(
                new Spec<ShippingMethodZone>()
                    .Where(z => z.ShippingMethodId == shippingMethodId)
                    .Include(z => z.Province)
                    .OrderBy(z => z.ProvinceId),
                cancellationToken);

        return zones.Select(MapZone).ToList();
    }

    public async Task<ShippingMethodZoneDto> UpsertZoneAsync(
        int shippingMethodId,
        int provinceId,
        UpsertShippingMethodZoneDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (dto.BaseCost < 0 || dto.CostPerKg < 0)
            throw new UnprocessableEntityException("هزینهٔ ارسال نمی‌تواند منفی باشد.", "VALIDATION_ERROR");

        if (dto.EstimatedDays < 0)
            throw new UnprocessableEntityException("تعداد روز تخمینی نمی‌تواند منفی باشد.", "VALIDATION_ERROR");

        if (!await _unitOfWork.Repository<ShippingMethod>().AnyAsync(m => m.ShippingMethodId == shippingMethodId, cancellationToken))
            throw new NotFoundException("روش ارسال یافت نشد.", "SHIPPING_METHOD_NOT_FOUND");

        var province = await _unitOfWork.Repository<Province>().GetByIdAsync(provinceId, cancellationToken)
            ?? throw new NotFoundException("استان یافت نشد.", "PROVINCE_NOT_FOUND");

        var zone = await _unitOfWork.Repository<ShippingMethodZone>()
            .FirstOrDefaultAsync(
                new Spec<ShippingMethodZone>()
                    .Where(z => z.ShippingMethodId == shippingMethodId && z.ProvinceId == provinceId)
                    .AsTracking(),
                cancellationToken);

        if (zone is null)
        {
            zone = new ShippingMethodZone
            {
                ShippingMethodId = shippingMethodId,
                ProvinceId = provinceId,
                BaseCost = dto.BaseCost,
                CostPerKg = dto.CostPerKg,
                EstimatedDays = dto.EstimatedDays,
                IsAvailable = dto.IsAvailable
            };
            await _unitOfWork.Repository<ShippingMethodZone>().AddAsync(zone, cancellationToken);
        }
        else
        {
            zone.BaseCost = dto.BaseCost;
            zone.CostPerKg = dto.CostPerKg;
            zone.EstimatedDays = dto.EstimatedDays;
            zone.IsAvailable = dto.IsAvailable;
            _unitOfWork.Repository<ShippingMethodZone>().Update(zone);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        zone.Province = province;
        return MapZone(zone);
    }

    public async Task<bool> DeleteZoneAsync(int shippingMethodId, int provinceId, CancellationToken cancellationToken = default)
    {
        var zone = await _unitOfWork.Repository<ShippingMethodZone>()
            .FirstOrDefaultAsync(
                new Spec<ShippingMethodZone>()
                    .Where(z => z.ShippingMethodId == shippingMethodId && z.ProvinceId == provinceId)
                    .AsTracking(),
                cancellationToken);

        if (zone is null)
            return false;

        _unitOfWork.Repository<ShippingMethodZone>().Delete(zone);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static ShippingMethodZoneDto MapZone(ShippingMethodZone z) => new()
    {
        ShippingMethodZoneId = z.ShippingMethodZoneId,
        ShippingMethodId = z.ShippingMethodId,
        ProvinceId = z.ProvinceId,
        ProvinceName = z.Province?.ProvinceName ?? string.Empty,
        BaseCost = z.BaseCost,
        CostPerKg = z.CostPerKg,
        EstimatedDays = z.EstimatedDays,
        IsAvailable = z.IsAvailable
    };
}