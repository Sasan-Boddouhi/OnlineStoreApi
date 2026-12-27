using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataLayer.Migrations
{
    /// <inheritdoc />
    public partial class Phase15_Batch72_CouponAndReviewStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SellerReview_SellerId_IsApproved",
                table: "SellerReview");

            migrationBuilder.DropIndex(
                name: "IX_ProductReview_ProductId_IsApproved",
                table: "ProductReview");

            migrationBuilder.AddColumn<int>(
                name: "Status",
                table: "SellerReview",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Status",
                table: "ProductReview",
                type: "int",
                nullable: false,
                defaultValue: 0);

            // Batch 72: دادهٔ موجود حفظ می‌شود؛ تأییدشده‌ها Approved (۱) و بقیه Pending (۰) می‌شوند.
            migrationBuilder.Sql("UPDATE [SellerReview] SET [Status] = 1 WHERE [IsApproved] = 1;");
            migrationBuilder.Sql("UPDATE [ProductReview] SET [Status] = 1 WHERE [IsApproved] = 1;");

            migrationBuilder.DropColumn(
                name: "IsApproved",
                table: "SellerReview");

            migrationBuilder.DropColumn(
                name: "IsApproved",
                table: "ProductReview");

            migrationBuilder.AddColumn<int>(
                name: "DiscountType",
                table: "Coupon",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "FixedAmount",
                table: "Coupon",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "StartsAtUtc",
                table: "Coupon",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SellerReview_SellerId_Status",
                table: "SellerReview",
                columns: new[] { "SellerId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductReview_ProductId_Status",
                table: "ProductReview",
                columns: new[] { "ProductId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SellerReview_SellerId_Status",
                table: "SellerReview");

            migrationBuilder.DropIndex(
                name: "IX_ProductReview_ProductId_Status",
                table: "ProductReview");

            migrationBuilder.AddColumn<bool>(
                name: "IsApproved",
                table: "SellerReview",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsApproved",
                table: "ProductReview",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Batch 72: معنای قبلی بازمی‌گردد؛ Approved به IsApproved = 1 و Pending/Rejected به 0.
            migrationBuilder.Sql("UPDATE [SellerReview] SET [IsApproved] = 1 WHERE [Status] = 1;");
            migrationBuilder.Sql("UPDATE [ProductReview] SET [IsApproved] = 1 WHERE [Status] = 1;");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "SellerReview");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "ProductReview");

            migrationBuilder.DropColumn(
                name: "DiscountType",
                table: "Coupon");

            migrationBuilder.DropColumn(
                name: "FixedAmount",
                table: "Coupon");

            migrationBuilder.DropColumn(
                name: "StartsAtUtc",
                table: "Coupon");

            migrationBuilder.CreateIndex(
                name: "IX_SellerReview_SellerId_IsApproved",
                table: "SellerReview",
                columns: new[] { "SellerId", "IsApproved" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductReview_ProductId_IsApproved",
                table: "ProductReview",
                columns: new[] { "ProductId", "IsApproved" });
        }
    }
}
