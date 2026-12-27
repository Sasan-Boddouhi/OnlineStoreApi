using Application.Entities;
using BusinessLogic.DTOs.ProductCategory;
using System;
using System.Linq.Expressions;

namespace BusinessLogic.Specifications.ProductCategories;

public static class ProductCategoryQueryConfig
{
    public static readonly string[] AllowedFields =
    {
        "categoryname",
        "slug",
        "parentcategoryid",
        "depth",
        "displayorder",
        "isactive"
    };

    // پروجکشن ساده (بدون زیردسته‌ها)
    public static Expression<Func<ProductCategory, ProductCategoryDto>> Projection =>
        pc => new ProductCategoryDto
        {
            ProductCategoryId = pc.CategoryId,
            Name = pc.CategoryName,
            IsActive = pc.IsActive,
            ParentCategoryId = pc.ParentCategoryId,
            Slug = pc.Slug,
            MaterializedPath = pc.MaterializedPath,
            Depth = pc.Depth,
            DisplayOrder = pc.DisplayOrder,
            Description = pc.Description,
            ImageUrl = pc.ImageUrl,
            IconUrl = pc.IconUrl,
            MetaTitle = pc.MetaTitle,
            MetaDescription = pc.MetaDescription
        };
}