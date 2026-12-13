using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataLayer.Migrations
{
    /// <summary>
    /// Batch 62 (PM-01): قرارداد سفارش — شمارهٔ یکتا، snapshot آدرس، زمان پرداخت/لغو و یادداشت مشتری.
    /// شماره از شناسه back-fill می‌شود و زمان پرداخت از اولین پرداخت موفق.
    /// </summary>
    public partial class Phase15_Batch62_OrderContract : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // شمارهٔ یکتا: ابتدا تهی‌پذیر، پر شدن از شناسه، سپس غیرتهی و index یکتا.
            migrationBuilder.AddColumn<string>(
                name: "OrderNumber",
                table: "Order",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE [Order]
                SET [OrderNumber] = N'OS' + RIGHT(N'00000000' + CAST([OrderId] AS nvarchar(20)), 8);
                """);

            migrationBuilder.AlterColumn<string>(
                name: "OrderNumber",
                table: "Order",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Order_OrderNumber",
                table: "Order",
                column: "OrderNumber",
                unique: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CancelledAtUtc",
                table: "Order",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerNote",
                table: "Order",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PaidAtUtc",
                table: "Order",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShippingCity",
                table: "Order",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShippingPostalCode",
                table: "Order",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShippingProvince",
                table: "Order",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            // زمان پرداخت از اولین پرداخت موفق (PaymentState.Succeeded = 2).
            migrationBuilder.Sql(
                """
                UPDATE o
                SET o.[PaidAtUtc] =
                    (SELECT MIN(p.[LastStateChangedAtUtc])
                     FROM [Payment] p
                     WHERE p.[OrderId] = o.[OrderId] AND p.[State] = 2)
                FROM [Order] o
                WHERE EXISTS
                    (SELECT 1 FROM [Payment] p WHERE p.[OrderId] = o.[OrderId] AND p.[State] = 2);
                """);

            // لغوهای گذشته: بهترین زمان موجود، آخرین تغییر ردیف است (OrderStatus.Cancelled = 4).
            migrationBuilder.Sql(
                """
                UPDATE [Order]
                SET [CancelledAtUtc] = [ModifiedOn]
                WHERE [Status] = 4 AND [CancelledAtUtc] IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Order_OrderNumber",
                table: "Order");

            migrationBuilder.DropColumn(
                name: "CancelledAtUtc",
                table: "Order");

            migrationBuilder.DropColumn(
                name: "CustomerNote",
                table: "Order");

            migrationBuilder.DropColumn(
                name: "OrderNumber",
                table: "Order");

            migrationBuilder.DropColumn(
                name: "PaidAtUtc",
                table: "Order");

            migrationBuilder.DropColumn(
                name: "ShippingCity",
                table: "Order");

            migrationBuilder.DropColumn(
                name: "ShippingPostalCode",
                table: "Order");

            migrationBuilder.DropColumn(
                name: "ShippingProvince",
                table: "Order");
        }
    }
}