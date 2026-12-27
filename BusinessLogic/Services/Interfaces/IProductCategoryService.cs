using BusinessLogic.DTOs.ProductCategory;

namespace BusinessLogic.Services.Interfaces;

/// <summary>
/// قرارداد دسته‌بندی محصول (Phase 0 / Phase 16 Batch 95: درخت چندسطحی + اسلاگ سئو).
/// </summary>
public interface IProductCategoryService
{
    Task<ProductCategoryDto> CreateAsync(
        CreateProductCategoryDto dto,
        CancellationToken cancellationToken = default);

    Task<ProductCategoryDto?> GetByIdAsync(
        int id,
        CancellationToken cancellationToken = default);

    Task<ProductCategoryDto?> GetBySlugAsync(
        string slug,
        CancellationToken cancellationToken = default);

    Task<IEnumerable<ProductCategoryDto>> GetAllAsync(
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CategoryTreeDto>> GetTreeAsync(
        CancellationToken cancellationToken = default);

    Task<ProductCategoryDto?> UpdateAsync(
        UpdateProductCategoryDto dto,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(
        int id,
        CancellationToken cancellationToken = default);
}