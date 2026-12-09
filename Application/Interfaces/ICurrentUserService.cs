using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Application.Interfaces
{
    public interface ICurrentUserService
    {

        int GetCurrentUserId();
        int? TryGetCurrentUserId();
        string GetCurrentUserName();
        string? GetCurrentUserRole();

        /// <summary>
        /// Batch 57 (F-21): آیا کاربر جاری مجوز <paramref name="permission"/> را دارد (از RolePermission،
        /// نه از نام نقش). سرویس‌ها به‌جای مقایسهٔ رشتهٔ نقش از این استفاده می‌کنند.
        /// </summary>
        Task<bool> HasPermissionAsync(string permission, CancellationToken cancellationToken = default);

        /// <summary>
        /// Batch 57: بررسی سریع مجوز از claimهای توکن (بدون دیتابیس). برای مسیرهای همگام مثل ماسک‌کردن
        /// جزئیات پرداخت. تصمیم‌های حساس endpoint همچنان از <see cref="HasPermissionAsync"/> و
        /// PermissionHandler با دیتابیس استفاده می‌کنند تا لغو دسترسی فوری اعمال شود.
        /// </summary>
        bool HasPermission(string permission);
    }
}
