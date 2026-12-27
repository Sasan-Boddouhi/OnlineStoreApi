using BusinessLogic.DTOs.Brand;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BusinessLogic.Services.Interfaces;

public interface IBrandService
{
    Task<IReadOnlyList<BrandDto>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<BrandDto?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    /// <summary>Phase 17 (Batch 115): دریافت برند بر اساس شناسهٔ سئو (Slug).</summary>
    Task<BrandDto?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default);
    Task<BrandDto> CreateAsync(CreateBrandDto dto, CancellationToken cancellationToken = default);
    Task<BrandDto?> UpdateAsync(int id, UpdateBrandDto dto, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default);
}