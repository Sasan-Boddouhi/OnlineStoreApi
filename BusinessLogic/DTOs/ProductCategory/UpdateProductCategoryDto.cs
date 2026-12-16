using System.ComponentModel.DataAnnotations;

namespace BusinessLogic.DTOs.ProductCategory
{
    public class UpdateProductCategoryDto
    {
        [Required]
        public int ProductCategoryId { get; set; }

        [Required]
        [MaxLength(100)]
        public string Name { get; set; } = null!;

        /// <summary>والد تازه؛ null بدون <see cref="ClearParent"/> یعنی والد فعلی دست نخورد.</summary>
        public int? ParentCategoryId { get; set; }

        /// <summary>true یعنی انتقال دسته به ریشه (ParentCategoryId = null).</summary>
        public bool ClearParent { get; set; }

        [MaxLength(150)]
        public string? Slug { get; set; }

        [MaxLength(250)]
        public string? Description { get; set; }

        public int? DisplayOrder { get; set; }

        [MaxLength(500)]
        public string? ImageUrl { get; set; }

        [MaxLength(500)]
        public string? IconUrl { get; set; }

        [MaxLength(200)]
        public string? MetaTitle { get; set; }

        [MaxLength(500)]
        public string? MetaDescription { get; set; }
    }
}