using Application.Entities;

namespace BusinessLogic.DTOs.Product;

/// <summary>Phase 16 (Batch 97) — خروجی فیلترهای جانبی (Faceted Search) برای فروشگاه‌ساز.</summary>
public sealed class ProductFacetsDto
{
    public int TotalMatchingProducts { get; set; }
    public decimal? MinPrice { get; set; }
    public decimal? MaxPrice { get; set; }
    public int InStockCount { get; set; }
    public int OnSaleCount { get; set; }
    public List<BrandFacetDto> Brands { get; set; } = new();
    public List<AttributeFacetDto> Attributes { get; set; } = new();
}

public sealed class BrandFacetDto
{
    public int BrandId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public int Count { get; set; }
}

public sealed class AttributeFacetDto
{
    public int AttributeDefinitionId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public AttributeDataType DataType { get; set; }
    public string? Unit { get; set; }
    public List<AttributeOptionFacetDto> Options { get; set; } = new();
    public decimal? MinNumber { get; set; }
    public decimal? MaxNumber { get; set; }
    public int TrueCount { get; set; }
    public int FalseCount { get; set; }
}

public sealed class AttributeOptionFacetDto
{
    public int AttributeOptionId { get; set; }
    public string Value { get; set; } = string.Empty;
    public string DisplayLabel { get; set; } = string.Empty;
    public string? ColorHex { get; set; }
    public int Count { get; set; }
}