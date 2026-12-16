using BusinessLogic.DTOs.ProductSubcategory;
using System.Collections.Generic;

namespace BusinessLogic.DTOs.ProductCategory
{
    public class ProductCategoryDto
    {
        public int ProductCategoryId { get; set; }
        public string Name { get; set; } = null!;
        public bool IsActive { get; set; }
        public int? ParentCategoryId { get; set; }
        public string Slug { get; set; } = string.Empty;
        public string MaterializedPath { get; set; } = "/";
        public int Depth { get; set; }
        public int DisplayOrder { get; set; }
        public string? Description { get; set; }
        public string? ImageUrl { get; set; }
        public string? IconUrl { get; set; }
        public string? MetaTitle { get; set; }
        public string? MetaDescription { get; set; }
        public List<CategoryBreadcrumbDto> Breadcrumbs { get; set; } = new();
        public List<ProductSubcategoryDto> Subcategories { get; set; } = new();
    }
}