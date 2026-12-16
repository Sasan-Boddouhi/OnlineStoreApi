namespace BusinessLogic.DTOs.ProductCategory;

/// <summary>Phase 16 (Batch 95) — یک گام در مسیر ناوبری (Breadcrumb) درخت دسته‌بندی.</summary>
public sealed class CategoryBreadcrumbDto
{
    public int CategoryId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public int Depth { get; set; }
}