using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Application.Entities
{
    [Table("ProductCategory")]
    public class ProductCategory : AuditableEntity
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int CategoryId { get; set; }
        [Required]
        [MaxLength(100)]
        public required string CategoryName { get; set; }
        [MaxLength(250)]
        public string? Description { get; set; }
        [Required]
        public bool IsActive { get; set; } = true;

        // ---------------- Phase 16 (Batch 95): درخت دسته‌بندی چندسطحی + سئو ----------------

        public int? ParentCategoryId { get; set; }

        [ForeignKey(nameof(ParentCategoryId))]
        public virtual ProductCategory? ParentCategory { get; set; }

        public virtual ICollection<ProductCategory> Children { get; set; } = new HashSet<ProductCategory>();

        [Required]
        [MaxLength(150)]
        public string Slug { get; set; } = "category-" + Guid.NewGuid().ToString("N")[..12];

        /// <summary>مسیر درختی به شکل <c>/1/5/12/</c> برای جست‌وجوی سریع زیرشاخه‌ها بدون CTE بازگشتی.</summary>
        [Required]
        [MaxLength(500)]
        public string MaterializedPath { get; set; } = "/";

        public int Depth { get; set; }

        public int DisplayOrder { get; set; }

        [MaxLength(500)]
        public string? ImageUrl { get; set; }

        [MaxLength(500)]
        public string? IconUrl { get; set; }

        [MaxLength(200)]
        public string? MetaTitle { get; set; }

        [MaxLength(500)]
        public string? MetaDescription { get; set; }

        public virtual ICollection<ProductSubcategory> Subcategories { get; set; } = new HashSet<ProductSubcategory>();
        public virtual ICollection<Product> Products { get; set; } = new HashSet<Product>();
        public virtual ICollection<CategoryAttribute> CategoryAttributes { get; set; } = new HashSet<CategoryAttribute>();
    }
}