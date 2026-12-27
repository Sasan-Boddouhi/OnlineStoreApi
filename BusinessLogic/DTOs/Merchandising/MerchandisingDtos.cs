using Application.Entities;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.Shared;

namespace BusinessLogic.DTOs.Merchandising;

public sealed class ProductTagDto
{
    public int ProductTagId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? ColorHex { get; set; }
    public bool IsActive { get; set; }
}

public sealed class CreateProductTagDto
{
    public string Name { get; set; } = string.Empty;
    public string? Slug { get; set; }
    public string? ColorHex { get; set; }
}

public sealed class SetProductTagsDto
{
    public List<int> TagIds { get; set; } = new();
}

public sealed class ProductCollectionDto
{
    public int ProductCollectionId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? BannerImageUrl { get; set; }
    public int SortOrder { get; set; }
    public DateTime? StartsAtUtc { get; set; }
    public DateTime? EndsAtUtc { get; set; }
    public bool IsActive { get; set; }
    public int ProductCount { get; set; }
}

public sealed class ProductCollectionDetailDto
{
    public ProductCollectionDto Collection { get; set; } = null!;
    public PagedResult<ProductDto> Products { get; set; } = null!;
}

public sealed class UpsertProductCollectionDto
{
    public string Title { get; set; } = string.Empty;
    public string? Slug { get; set; }
    public string? Description { get; set; }
    public string? BannerImageUrl { get; set; }
    public int SortOrder { get; set; }
    public DateTime? StartsAtUtc { get; set; }
    public DateTime? EndsAtUtc { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class SetCollectionProductsDto
{
    /// <summary>ترتیب قرارگیری محصولات در لیست همان SortOrder خواهد بود.</summary>
    public List<int> ProductIds { get; set; } = new();
}

public sealed class RelatedProductItemDto
{
    public ProductRelationType RelationType { get; set; }
    public bool IsAutomaticFallback { get; set; }
    public ProductDto Product { get; set; } = null!;
}

public sealed class SetProductRelationItemDto
{
    public int RelatedProductId { get; set; }
    public ProductRelationType RelationType { get; set; } = ProductRelationType.Related;
    public int SortOrder { get; set; }
}

public sealed class SetProductRelationsDto
{
    public List<SetProductRelationItemDto> Relations { get; set; } = new();
}