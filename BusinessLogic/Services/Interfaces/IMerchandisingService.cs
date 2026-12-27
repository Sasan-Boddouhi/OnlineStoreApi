using Application.Entities;
using BusinessLogic.DTOs.Merchandising;

namespace BusinessLogic.Services.Interfaces;

/// <summary>Phase 17 (Batch 101) — کالکشن‌ها/کمپین‌های فروش، برچسب‌ها و محصولات مرتبط/مکمل.</summary>
public interface IMerchandisingService
{
    Task<IReadOnlyList<ProductCollectionDto>> GetPublicCollectionsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProductCollectionDto>> GetAllCollectionsAsync(CancellationToken cancellationToken = default);
    Task<ProductCollectionDetailDto?> GetCollectionBySlugAsync(
        string slug,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);
    Task<ProductCollectionDto> CreateCollectionAsync(UpsertProductCollectionDto dto, CancellationToken cancellationToken = default);
    Task<ProductCollectionDto?> UpdateCollectionAsync(int id, UpsertProductCollectionDto dto, CancellationToken cancellationToken = default);
    Task<bool> DeleteCollectionAsync(int id, CancellationToken cancellationToken = default);
    Task<ProductCollectionDto?> SetCollectionProductsAsync(int id, SetCollectionProductsDto dto, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProductTagDto>> GetAllTagsAsync(CancellationToken cancellationToken = default);
    Task<ProductTagDto> CreateTagAsync(CreateProductTagDto dto, CancellationToken cancellationToken = default);
    Task<bool> DeleteTagAsync(int id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProductTagDto>> SetProductTagsAsync(int productId, SetProductTagsDto dto, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RelatedProductItemDto>> GetRelatedProductsAsync(
        int productId,
        ProductRelationType? relationType = null,
        int limit = 8,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RelatedProductItemDto>> SetProductRelationsAsync(
        int productId,
        SetProductRelationsDto dto,
        CancellationToken cancellationToken = default);
}