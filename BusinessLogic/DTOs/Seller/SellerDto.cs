using Application.Entities;

namespace BusinessLogic.DTOs.Seller
{
    /// <summary>
    /// مشخصات کامل فروشنده برای خود فروشنده و ادمین (شامل وضعیت KYC).
    /// نمای عمومی (<see cref="SellerPublicDto"/>) هیچ دادهٔ خصوصی‌ای از این‌ها ندارد.
    /// </summary>
    public class SellerDto
    {
        public int SellerId { get; set; }
        public int UserId { get; set; }
        public string StoreName { get; set; } = null!;
        public string? Slug { get; set; }
        public string? Description { get; set; }
        public SellerStatus Status { get; set; }
        public bool IsActive { get; set; }

        /// <summary>
        /// Batch 65: نرخ کمیسیون اختصاصی فروشنده به درصد؛ null یعنی نرخ پیش‌فرض پلتفرم.
        /// فقط در نمای مالک/ادمین برمی‌گردد، نه در <see cref="SellerPublicDto"/>.
        /// </summary>
        public decimal? CommissionRate { get; set; }

        /// <summary>Phase 7: میانگین امتیاز نظرات تأییدشده.</summary>
        public double AverageRating { get; set; }

        /// <summary>Phase 7: تعداد نظرات تأییدشده.</summary>
        public int ReviewCount { get; set; }

        // ---------------- Batch 50 (CEO-03): KYC و حساب بانکی (فقط مالک/ادمین) ----------------

        public SellerKycStatus KycStatus { get; set; }
        public SellerLegalType LegalType { get; set; }
        public string? NationalId { get; set; }
        public string? CompanyId { get; set; }
        public string? EconomicCode { get; set; }
        public string? BusinessPhone { get; set; }
        public DateTime? KycSubmittedAtUtc { get; set; }
        public DateTime? KycReviewedAtUtc { get; set; }
        public string? KycReviewNote { get; set; }

        /// <summary>حساب بانکی ثبت‌شده؛ شبا و نام صاحب حساب فقط برای مالک/ادمین است.</summary>
        public SellerBankAccountDto? BankAccount { get; set; }
    }

    public class SellerBankAccountDto
    {
        public string Sheba { get; set; } = null!;
        public string HolderName { get; set; } = null!;
        public bool IsVerified { get; set; }
        public DateTime? VerifiedAtUtc { get; set; }
    }

    /// <summary>
    /// Batch 50: نمای عمومی فروشگاه برای نمایش بدون ورود. شناسهٔ کاربر، مدارک KYC و اطلاعات بانکی
    /// عمداً وجود ندارند؛ فروشندهٔ غیرتأییدشده یا غیرفعال هم اصلاً نمایش داده نمی‌شود (404).
    /// </summary>
    public class SellerPublicDto
    {
        public int SellerId { get; set; }
        public string StoreName { get; set; } = null!;
        public string? Slug { get; set; }
        public string? Description { get; set; }
        public SellerStatus Status { get; set; }
        public bool IsActive { get; set; }
        public double AverageRating { get; set; }
        public int ReviewCount { get; set; }
    }
}