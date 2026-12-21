using Application.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace BusinessLogic.DTOs.Product
{
    public class UpdateProductDto
    {
        public int ProductId { get; set; }
        public string Name { get; set; } = string.Empty;
        /// <summary>Phase 17 (Batch 115): شناسهٔ زیردسته‌بندی؛ null یعنی بدون تغییر.</summary>
        public int? SubcategoryId { get; set; }
        /// <summary>Phase 16 (Batch 95): شناسهٔ گرهٔ درخت دسته‌بندی؛ null یعنی بدون تغییر.</summary>
        public int? CategoryId { get; set; }
        public string Description { get; set; } = string.Empty;
        public string? ShortDescription { get; set; }
        public string? FullDescription { get; set; }
        public string? MetaTitle { get; set; }
        public string? MetaDescription { get; set; }
        public string? SizeGuideOrSpecJson { get; set; }

        // Batch 61: Price/Barcode/ImageUrl/ExpirationDate از محصول حذف شدند (قیمت روی Listing،
        // بارکد روی واریانت، تصویر شاخص از گالری).
        public UnitOfMeasurement? Unit { get; set; }
        public bool? IsActive { get; set; }
        /// <summary>
        /// برند تازهٔ محصول. null یعنی «بدون تغییر» (مانند Unit/IsActive)، نه «حذف برند».
        /// </summary>
        public int? BrandId { get; set; }

        /// <summary>
        /// Batch 49b: true برند محصول را پاک می‌کند (BrandId = null). همراه با <see cref="BrandId"/> مجاز نیست (422).
        /// چون null در <see cref="BrandId"/> «بدون تغییر» است، پاک کردن فقط با این پرچم صریح ممکن است.
        /// </summary>
        public bool ClearBrand { get; set; }
    }
}