using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataLayer.Migrations
{
    /// <inheritdoc />
    public partial class Phase15_Batch70_DropLogsAndCustomerStats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Batch 70 / F-37: ستون‌های وفاداری و آمار هیچ‌جا نوشته نمی‌شوند، ولی حذفشان برگشت‌ناپذیر است.
            // اگر در محیطی مقدار غیرپیش‌فرض دارند، مهاجرت متوقف می‌شود تا ابتدا خروجی گرفته شود.
            migrationBuilder.Sql(@"
IF EXISTS (
    SELECT 1 FROM [Customer]
    WHERE [Points] <> 0 OR [LoyaltyLevel] <> 0 OR [TotalSpent] <> 0 OR [OrderCount] <> 0
       OR [LastLoginDate] IS NOT NULL OR [LastPurchaseDate] IS NOT NULL)
BEGIN
    THROW 50000, N'Customer loyalty/stat columns contain data; export them before Phase15_Batch70_DropLogsAndCustomerStats.', 1;
END");

            // جدول Logs هرگز پر نشده است (Serilog فقط روی کنسول می‌نویسد)؛ اگر ردیفی باشد، پاک کردنش داده است.
            migrationBuilder.Sql(@"
IF EXISTS (SELECT 1 FROM [Logs])
BEGIN
    THROW 50000, N'Logs is not empty; archive its rows before Phase15_Batch70_DropLogsAndCustomerStats.', 1;
END");

            migrationBuilder.DropTable(
                name: "Logs");

            migrationBuilder.DropColumn(
                name: "LastLoginDate",
                table: "Customer");

            migrationBuilder.DropColumn(
                name: "LastPurchaseDate",
                table: "Customer");

            migrationBuilder.DropColumn(
                name: "LoyaltyLevel",
                table: "Customer");

            migrationBuilder.DropColumn(
                name: "OrderCount",
                table: "Customer");

            migrationBuilder.DropColumn(
                name: "Points",
                table: "Customer");

            migrationBuilder.DropColumn(
                name: "TotalSpent",
                table: "Customer");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Batch 70: بازگردانی ساختار ممکن است، اما مقادیرِ حذف‌شده برنمی‌گردند؛ ستون‌ها با پیش‌فرض/تهی ساخته می‌شوند.
            migrationBuilder.AddColumn<DateTime>(
                name: "LastLoginDate",
                table: "Customer",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastPurchaseDate",
                table: "Customer",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LoyaltyLevel",
                table: "Customer",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrderCount",
                table: "Customer",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Points",
                table: "Customer",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalSpent",
                table: "Customer",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "Logs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Exception = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Level = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Message = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    MessageTemplate = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Properties = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    TimeStamp = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Logs", x => x.Id);
                });
        }
    }
}
