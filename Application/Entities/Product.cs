using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Application.Entities
{
    [Table("Product")]
    public class Product : AuditableEntity
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int ProductId { get; set; }
        [Required]
        [MaxLength(100)]
        public required string Name { get; set; }
        [MaxLength(250)]
        public string? Description { get; set; }

        // ---------------- Phase 16 (Batch 97): محتوای غنی محصول و سئو ----------------

        [MaxLength(500)]
        public string? ShortDescription { get; set; }

        public string? FullDescription { get; set; }

        [MaxLength(200)]
        public string? MetaTitle { get; set; }

        [MaxLength(500)]
        public string? MetaDescription { get; set; }

        /// <summary>راهنمای سایز (پوشاک) یا مشخصات/جداول JSON دلخواه هر صنف.</summary>
        public string? SizeGuideOrSpecJson { get; set; }

        /// <summary>متن نرمال‌شدهٔ فارسی برای جست‌وجوی سریع (ی/ک و ارقام یکدست).</summary>
        [MaxLength(500)]
        public string? NormalizedSearchText { get; set; }

        /// <summary>
        /// Batch 61 (S3، S9، PM-02): شناسهٔ یکتای سئو. در ساخت/ویرایش از نام ساخته می‌شود و برای رکوردهای
        /// قدیمی در مایگریشن پر می‌شود. قیمت، بارکد، تصویر شاخص و تاریخ انقضا دیگر روی محصول نیستند:
        /// قیمت و موجودی از پیشنهاد فروش، بارکد از واریانت، و تصویر شاخص از گالری خوانده می‌شوند.
        /// </summary>
        [Required]
        [MaxLength(120)]
        public string Slug { get; set; } = "product-" + Guid.NewGuid().ToString("N")[..12];

        [Required]
        public UnitOfMeasurement Unit { get; set; }

        /// <summary>Phase 17 (Batch 115): زیردسته‌بندی کلاسیک اختیاری است تا محصولات بتوانند مستقیم روی درخت ProductCategory قرار بگیرند.</summary>
        public int? SubcategoryId { get; set; }

        [ForeignKey("SubcategoryId")]
        public virtual ProductSubcategory? Subcategory { get; set; }

        /// <summary>
        /// Phase 16 (Batch 95): پیوند مستقیم محصول به گرهٔ درخت دسته‌بندی چندسطحی.
        /// اگر در ساخت محصول ارسال نشود، به‌طور خودکار برابر <c>Subcategory.CategoryId</c> تنظیم می‌شود.
        /// </summary>
        public int? CategoryId { get; set; }

        [ForeignKey(nameof(CategoryId))]
        public virtual ProductCategory? Category { get; set; }

        public int? BrandId { get; set; }

        [ForeignKey(nameof(BrandId))]
        public virtual Brand? Brand { get; set; }

        [Required]
        public bool IsActive { get; set; } = true;

        /// <summary>
        /// Phase 6: موجودی و پیشنهاد فروش دیگر مستقیم به Product وصل نیستند.
        /// مسیر: Product → ProductVariant → SellerProduct (Listing) → Inventory.
        /// </summary>
        public virtual ICollection<ProductVariant> Variants { get; set; } = new HashSet<ProductVariant>();

        /// <summary>Phase 6: تعریف ویژگی‌های محصول (رنگ، سایز، ...).</summary>
        public virtual ICollection<ProductAttribute> Attributes { get; set; } = new HashSet<ProductAttribute>();

        /// <summary>Phase 16 (Batch 96): مشخصات فنی ساختاریافتهٔ محصول.</summary>
        public virtual ICollection<ProductSpecValue> SpecValues { get; set; } = new HashSet<ProductSpecValue>();

        /// <summary>Phase 17 (Batch 101): برچسب‌ها و عضویت در کالکشن‌های فروش.</summary>
        public virtual ICollection<ProductTagLink> TagLinks { get; set; } = new HashSet<ProductTagLink>();
        public virtual ICollection<ProductCollectionItem> CollectionItems { get; set; } = new HashSet<ProductCollectionItem>();

        /// <summary>Phase 7: نظرات تأییدشده مبنای محاسبهٔ میانگین امتیاز هستند.</summary>
        public virtual ICollection<ProductReview> Reviews { get; set; } = new HashSet<ProductReview>();

        // ---------------- Phase 9 (R33): کش امتیاز ----------------
        // در فاز ۷ عمداً cacheنشدیم؛ اما با رشد کاتالوگ، زیرکوئری AVG/COUNT روی هر
        // خواندن محصول گران شد. اکنون cache داریم و **هر مسیری که تأیید نظر را
        // تغییر دهد باید Recalculate را صدا بزند** (ReviewRatingCacheService).
        /// <summary>میانگین امتیاز نظرات تأییدشده (کش).</summary>
        public double AverageRating { get; set; }

        /// <summary>تعداد نظرات تأییدشده (کش).</summary>
        public int ReviewCount { get; set; }

        /// <summary>Phase 5: گالری تصاویر محصول.</summary>
        public virtual ICollection<ProductImage> Images { get; set; } = new HashSet<ProductImage>();
    }
    public enum UnitOfMeasurement
    {
        Piece,          // عدد
        Kilogram,       // کیلوگرم
        gram,           // گرم  
        Liter,          // لیتر
        Meter,          // متر
        Centimeter,     // سانتیمتر
        Millimeter      // میلیمتر
    }
}