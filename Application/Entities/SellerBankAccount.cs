using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities
{
    /// <summary>
    /// Batch 50 (CEO-03): حساب بانکی فروشنده. شبا با «IR» و ۲۴ رقم و رقم کنترل mod-97 ذخیره می‌شود.
    /// تسویه فقط وقتی ممکن است که حساب وجود داشته و <see cref="IsVerified"/> باشد
    /// (تأیید KYC حساب را وارسی می‌کند). هر فروشنده حداکثر یک حساب دارد.
    /// </summary>
    [Table("SellerBankAccount")]
    public class SellerBankAccount : AuditableEntity
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int SellerBankAccountId { get; set; }

        public int SellerId { get; set; }

        [ForeignKey(nameof(SellerId))]
        public virtual Seller Seller { get; set; } = null!;

        /// <summary>شبای حساب به شکل استاندارد <c>IR</c> + ۲۴ رقم (۲۶ کاراکتر).</summary>
        [Required]
        [MaxLength(26)]
        public string Sheba { get; set; } = null!;

        /// <summary>نام صاحب حساب؛ باید با نام صاحب فروشگاه بخواند.</summary>
        [Required]
        [MaxLength(150)]
        public string HolderName { get; set; } = null!;

        /// <summary>آیا ادمین در جریان تأیید KYC این حساب را وارسی کرده است.</summary>
        public bool IsVerified { get; set; }

        public DateTime? VerifiedAtUtc { get; set; }

        /// <summary>به‌روزرسانی مشخصات حساب؛ هر تغییر، وارسی قبلی را باطل می‌کند.</summary>
        public void ChangeDetails(string sheba, string holderName)
        {
            Sheba = sheba;
            HolderName = holderName;
            IsVerified = false;
            VerifiedAtUtc = null;
        }

        public void Verify(DateTime verifiedAtUtc)
        {
            IsVerified = true;
            VerifiedAtUtc = verifiedAtUtc;
        }
    }
}