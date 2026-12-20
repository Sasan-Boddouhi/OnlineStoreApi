using Application.Entities;
using BusinessLogic.DTOs.Catalog;
using BusinessLogic.DTOs.Media;
using BusinessLogic.DTOs.Merchandising;
using BusinessLogic.DTOs.ProductCategory;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace BusinessLogic.DTOs.Product
{
    public class ProductDto
    {
        public required int ProductId { get; set; }
        public required string Name { get; set; }

        /// <summary>Batch 61: شناسهٔ یکتای سئو؛ مسیر <c>GET products/by-slug/{slug}</c>.</summary>
        public required string Slug { get; set; }
        public string? Description { get; set; }
        public string? ShortDescription { get; set; }
        public string? FullDescription { get; set; }
        public string? MetaTitle { get; set; }
        public string? MetaDescription { get; set; }
        public string? SizeGuideOrSpecJson { get; set; }
        public required int SubcategoryId { get; set; }
        public bool IsActive { get; set; } = true;
        public required string SubcategoryName { get; set; }
        public required int CategoryId { get; set; }
        public required string CategoryName { get; set; }

        /// <summary>Phase 16 (Batch 95): شناسهٔ سئو و مسیر ناوبری (Breadcrumb) دستهٔ محصول در درخت.</summary>
        public string? CategorySlug { get; set; }
        public List<CategoryBreadcrumbDto> CategoryPath { get; set; } = new();
        public UnitOfMeasurement Unit { get; set; }
        public int? BrandId { get; set; }
        public string? BrandName { get; set; }

        /// <summary>Batch 61: کمترین قیمت پیشنهادهای فعال و قابل نمایش؛ null اگر پیشنهادی نباشد.</summary>
        public decimal? MinPrice { get; set; }

        /// <summary>Phase 16 (Batch 97): قیمت خط‌خوردهٔ متناظر با کمترین قیمت (در صورت تخفیف فعال).</summary>
        public decimal? MinCompareAtPrice { get; set; }

        /// <summary>Phase 16 (Batch 97): بیشترین درصد تخفیف فعال بین پیشنهادهای این محصول (۱ تا ۹۹؛ null بدون تخفیف).</summary>
        public int? MaxDiscountPercent { get; set; }

        /// <summary>Batch 61: دست‌کم یک پیشنهاد قابل خرید با موجودی فعال بیشتر از صفر دارد.</summary>
        public bool InStock { get; set; }

        /// <summary>Batch 61: تعداد فروشندگان متمایز با پیشنهاد فعال و قابل نمایش.</summary>
        public int SellerCount { get; set; }

        /// <summary>Batch 61: تصویر شاخص گالری (IsPrimary، وگرنه اولین تصویر بر اساس SortOrder).</summary>
        public string? PrimaryImageUrl { get; set; }

        /// <summary>Phase 5: گالری تصاویر، مرتب‌شده بر اساس SortOrder.</summary>
        public List<ProductImageDto> Images { get; set; } = new();

        /// <summary>Phase 6: واریانت‌های محصول همراه با مقادیر ویژگی‌هایشان.</summary>
        public List<ProductVariantDto> Variants { get; set; } = new();

        /// <summary>Phase 7: میانگین امتیاز نظرات تأییدشده (۰ اگر نظری نباشد).</summary>
        public double AverageRating { get; set; }

        /// <summary>Phase 7: تعداد نظرات تأییدشده.</summary>
        public int ReviewCount { get; set; }

        /// <summary>Phase 16 (Batch 97): جدول مشخصات فنی ساختاریافتهٔ محصول.</summary>
        public List<ProductSpecValueDto> Specs { get; set; } = new();

        /// <summary>Phase 17 (Batch 101): برچسب‌ها/نشان‌های محصول.</summary>
        public List<ProductTagDto> Tags { get; set; } = new();
    }
}