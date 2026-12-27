namespace Application.Common.Constants;

/// <summary>
/// Batch 57 (F-21, SEC-02): کدهای مجوز پایدار. مرجع هر تصمیم دسترسی همین کدها هستند، نه نام نقش.
/// مقادیر دقیقاً همان Seed جدول Permission هستند.
/// </summary>
public static class PermissionCodes
{
    public const string AdminFull = "admin.full";
    public const string CatalogProductsWrite = "catalog.products.write";
    public const string UsersManage = "users.manage";
    public const string EmployeesManage = "employees.manage";
    public const string OrdersRead = "orders.read";
    public const string SellerManage = "seller.manage";
    public const string FinanceRead = "finance.read";
}