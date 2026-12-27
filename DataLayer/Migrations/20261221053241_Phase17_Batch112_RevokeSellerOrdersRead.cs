using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataLayer.Migrations
{
    /// <inheritdoc />
    public partial class Phase17_Batch112_RevokeSellerOrdersRead : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Phase 17 (Batch 112): حذف دسترسی سراسری orders.read از نقش Seller برای بستن IDOR روی سفارش‌های مشتریان دیگر.
            migrationBuilder.Sql(@"
                DELETE rp
                FROM [RolePermission] rp
                INNER JOIN [Role] r ON r.[RoleId] = rp.[RoleId]
                INNER JOIN [Permission] p ON p.[PermissionId] = rp.[PermissionId]
                WHERE r.[Code] = N'Seller' AND p.[Code] = N'orders.read';
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                INSERT INTO [RolePermission] ([RoleId], [PermissionId])
                SELECT r.[RoleId], p.[PermissionId]
                FROM [Role] r
                CROSS JOIN [Permission] p
                WHERE r.[Code] = N'Seller' AND p.[Code] = N'orders.read'
                  AND NOT EXISTS (
                      SELECT 1 FROM [RolePermission] rp
                      WHERE rp.[RoleId] = r.[RoleId] AND rp.[PermissionId] = p.[PermissionId]
                  );
            ");
        }
    }
}
