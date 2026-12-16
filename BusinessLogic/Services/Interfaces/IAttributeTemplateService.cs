using BusinessLogic.DTOs.Catalog;

namespace BusinessLogic.Services.Interfaces;

/// <summary>
/// Phase 16 (Batch 96) — مدیریت ویژگی‌های سراسری، قالب ویژگی‌های دسته‌بندی (با ارث‌بری)،
/// مشخصات فنی محصول و پریست‌های آمادهٔ صنفی (پوشاک، ابزارآلات و ...).
/// </summary>
public interface IAttributeTemplateService
{
    Task<IReadOnlyList<AttributeDefinitionDto>> GetAllDefinitionsAsync(
        bool? isVariantAxis = null,
        bool? isFilterable = null,
        CancellationToken cancellationToken = default);

    Task<AttributeDefinitionDto?> GetDefinitionByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<AttributeDefinitionDto> CreateDefinitionAsync(CreateAttributeDefinitionDto dto, CancellationToken cancellationToken = default);
    Task<AttributeDefinitionDto?> UpdateDefinitionAsync(int id, UpdateAttributeDefinitionDto dto, CancellationToken cancellationToken = default);
    Task<bool> DeleteDefinitionAsync(int id, CancellationToken cancellationToken = default);

    Task<AttributeOptionDto> AddOptionAsync(int attributeDefinitionId, CreateAttributeOptionDto dto, CancellationToken cancellationToken = default);
    Task<bool> DeleteOptionAsync(int attributeDefinitionId, int optionId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CategoryAttributeDto>> GetCategoryAttributesAsync(
        int categoryId,
        bool includeInherited = true,
        CancellationToken cancellationToken = default);

    Task<CategoryAttributeDto> AssignCategoryAttributeAsync(
        int categoryId,
        AssignCategoryAttributeDto dto,
        CancellationToken cancellationToken = default);

    Task<bool> RemoveCategoryAttributeAsync(
        int categoryId,
        int attributeDefinitionId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProductSpecValueDto>> GetProductSpecsAsync(int productId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProductSpecValueDto>> SetProductSpecsAsync(
        int productId,
        SetProductSpecsDto dto,
        CancellationToken cancellationToken = default);

    Task<ApplyCatalogPresetResultDto> ApplyCatalogPresetAsync(string presetName, CancellationToken cancellationToken = default);
}