using Application.Entities;
using System.ComponentModel.DataAnnotations;

namespace BusinessLogic.DTOs.Seller
{
    /// <summary>
    /// Batch 50 (CEO-03): ارسال مدارک احراز هویت و حساب بانکی توسط فروشنده.
    /// شخص حقیقی باید کد ملی و شخص حقوقی باید شناسهٔ ملی شرکت را بدهد؛ کد اقتصادی اختیاری است.
    /// </summary>
    public class SubmitSellerKycDto
    {
        public SellerLegalType LegalType { get; set; } = SellerLegalType.Person;

        /// <summary>کد ملی ۱۰ رقمی (برای شخص حقیقی الزامی).</summary>
        [MaxLength(10)]
        public string? NationalId { get; set; }

        /// <summary>شناسهٔ ملی شرکت ۱۱ رقمی (برای شخص حقوقی الزامی).</summary>
        [MaxLength(11)]
        public string? CompanyId { get; set; }

        /// <summary>کد اقتصادی اختیاری (۱۰ تا ۱۲ رقم).</summary>
        [MaxLength(12)]
        public string? EconomicCode { get; set; }

        /// <summary>تلفن کاری؛ با همان نرمال‌ساز شمارهٔ موبایل ذخیره می‌شود.</summary>
        [Required]
        [MaxLength(20)]
        public string BusinessPhone { get; set; } = null!;

        /// <summary>شبا با پیشوند IR و ۲۴ رقم.</summary>
        [Required]
        [MaxLength(40)]
        public string Sheba { get; set; } = null!;

        /// <summary>نام صاحب حساب بانکی.</summary>
        [Required]
        [MaxLength(150)]
        public string BankAccountHolderName { get; set; } = null!;
    }

    /// <summary>Batch 50: تصمیم ادمین دربارهٔ KYC (تأیید، رد یا تعلیق). دلیل برای رد/تعلیق الزامی است.</summary>
    public class SellerKycDecisionDto
    {
        [MaxLength(500)]
        public string? Reason { get; set; }
    }
}