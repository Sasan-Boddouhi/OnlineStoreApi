using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataLayer.Migrations
{
    /// <inheritdoc />
    public partial class Phase15_Batch71_DropUnusedColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RefreshToken_AbsoluteExpiry",
                table: "RefreshToken");

            migrationBuilder.DropColumn(
                name: "AbsoluteExpiry",
                table: "RefreshToken");

            migrationBuilder.DropColumn(
                name: "FamilyCreatedAt",
                table: "RefreshToken");

            migrationBuilder.DropColumn(
                name: "TokenHash",
                table: "RefreshToken");

            migrationBuilder.DropColumn(
                name: "IsActive",
                table: "Payment");

            migrationBuilder.DropColumn(
                name: "PaymentMethod",
                table: "Payment");

            migrationBuilder.DropColumn(
                name: "Description",
                table: "OrderItem");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Batch 71: ساختار برمی‌گردد، ولی TokenHash/FamilyCreatedAt/AbsoluteExpiry با دادهٔ واقعی قابل بازسازی نیستند.
            // ستون‌های توکن nullable ساخته می‌شوند (کد قدیمی با NULL همهٔ توکن‌ها را رد می‌کند؛ کاربر دوباره وارد می‌شود).
            migrationBuilder.AddColumn<DateTime>(
                name: "AbsoluteExpiry",
                table: "RefreshToken",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FamilyCreatedAt",
                table: "RefreshToken",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TokenHash",
                table: "RefreshToken",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                table: "Payment",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "PaymentMethod",
                table: "Payment",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "OrderItem",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_RefreshToken_AbsoluteExpiry",
                table: "RefreshToken",
                column: "AbsoluteExpiry");
        }
    }
}
