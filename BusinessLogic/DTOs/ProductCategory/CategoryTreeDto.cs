using BusinessLogic.DTOs.ProductSubcategory;
using System.Collections.Generic;

namespace BusinessLogic.DTOs.ProductCategory;

public class CategoryTreeDto
{
    public int CategoryId { get; set; }
    public int? ParentCategoryId { get; set; }
    public string Name { get; set; } = null!;
    public string Slug { get; set; } = string.Empty;
    public int Depth { get; set; }
    public int DisplayOrder { get; set; }
    public string? ImageUrl { get; set; }
    public string? IconUrl { get; set; }
    public bool IsActive { get; set; }
    public List<CategoryTreeDto> Children { get; set; } = new();
    public List<ProductSubcategoryDto> Subcategories { get; set; } = new();
}