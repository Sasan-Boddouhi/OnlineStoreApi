using Application.Entities;
using System.ComponentModel.DataAnnotations;

namespace BusinessLogic.DTOs.Product
{
    public class CreateProductDto
    {
        [Required(ErrorMessage = "نام محصول الزامی است.")]
        [MaxLength(100)]
        public string Name { get; set; } = null!;

        // Batch 61 (S3، PM-02): قیمت روی محصول نیست؛ فروشنده قیمت را روی پیشنهاد فروش (Listing) می‌گذارد.

        [Required(ErrorMessage = "واحد اندازه‌گیری الزامی است.")]
        public UnitOfMeasurement Unit { get; set; }

        [Required(ErrorMessage = "زیردسته‌بندی باید انتخاب شود.")]
        public int SubcategoryId { get; set; }

        /// <summary>Phase 16 (Batch 95): شناسهٔ اختیاری گرهٔ درخت دسته‌بندی (در صورت خالی بودن از زیردسته‌بندی گرفته می‌شود).</summary>
        public int? CategoryId { get; set; }

        /// <summary>Batch 61: بارکد به واریانت پیش‌فرض منتقل می‌شود.</summary>
        [MaxLength(20)]
        public string? Barcode { get; set; }

        [MaxLength(250)]
        public string? Description { get; set; }

        [MaxLength(500)]
        public string? ShortDescription { get; set; }

        public string? FullDescription { get; set; }

        [MaxLength(200)]
        public string? MetaTitle { get; set; }

        [MaxLength(500)]
        public string? MetaDescription { get; set; }

        public string? SizeGuideOrSpecJson { get; set; }

        public int? BrandId { get; set; }
    }
}