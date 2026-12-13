using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities
{
    /// <summary>
    /// نقش امنیتی (Phase 1). Codeهای اولیه مطابق ساختار پیشین نقش‌ها نام‌گذاری شده‌اند
    /// و پس از حذف کامل ماژول Employee (Batch 73) تنها مدل نقش سامانه هستند.
    /// </summary>
    [Table("Role")]
    [Index(nameof(Code), IsUnique = true)]
    public class Role : AuditableEntity
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int RoleId { get; set; }

        [Required]
        [StringLength(50)]
        public required string Code { get; set; }

        [Required]
        [StringLength(100)]
        public required string DisplayName { get; set; }

        public bool IsSystem { get; set; }

        public bool IsActive { get; set; } = true;

        [StringLength(200)]
        public string? Description { get; set; }

        public virtual ICollection<RolePermission> RolePermissions { get; set; } = new HashSet<RolePermission>();

        public virtual ICollection<UserRole> UserRoles { get; set; } = new HashSet<UserRole>();
    }
}