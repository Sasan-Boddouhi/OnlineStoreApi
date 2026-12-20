using BusinessLogic.DTOs.Shipping;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BusinessLogic.Services.Interfaces;

public interface IShippingMethodService
{
    Task<IReadOnlyList<ShippingMethodDto>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<ShippingMethodDto?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<ShippingMethodDto> CreateAsync(CreateShippingMethodDto dto, CancellationToken cancellationToken = default);
    Task<ShippingMethodDto?> UpdateAsync(int id, UpdateShippingMethodDto dto, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ShippingMethodZoneDto>> GetZonesAsync(int shippingMethodId, CancellationToken cancellationToken = default);
    Task<ShippingMethodZoneDto> UpsertZoneAsync(int shippingMethodId, int provinceId, UpsertShippingMethodZoneDto dto, CancellationToken cancellationToken = default);
    Task<bool> DeleteZoneAsync(int shippingMethodId, int provinceId, CancellationToken cancellationToken = default);
}