using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataLayer.Migrations
{
    /// <inheritdoc />
    public partial class Phase15_Batch74_OrderReceipt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "dbo");

            migrationBuilder.CreateSequence(
                name: "OrderReceiptSequence",
                schema: "dbo");

            migrationBuilder.AddColumn<string>(
                name: "CancellationOrCreditReason",
                table: "Invoice",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CancelledAtUtc",
                table: "Invoice",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CreditedAmount",
                table: "Invoice",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreditedAtUtc",
                table: "Invoice",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsOfficialInvoice",
                table: "Invoice",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "ReceiptSequenceNumber",
                table: "Invoice",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ShippingAmount",
                table: "Invoice",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "VatAmount",
                table: "Invoice",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "VatRate",
                table: "Invoice",
                type: "decimal(5,2)",
                nullable: false,
                defaultValue: 0m);

            // Start sequence strictly after highest existing InvoiceId while preserving legacy InvoiceNumber values.
            migrationBuilder.Sql(@"
DECLARE @nextSeq bigint = ISNULL((SELECT MAX([InvoiceId]) FROM [Invoice]), 0) + 1;
DECLARE @sql nvarchar(200) = N'ALTER SEQUENCE [dbo].[OrderReceiptSequence] RESTART WITH ' + CAST(@nextSeq AS nvarchar(30)) + N';';
EXEC sp_executesql @sql;
");

            // Backfill ShippingAmount, DiscountAmount, and true SubTotalAmount for legacy receipts stored with SubTotal == Total.
            migrationBuilder.Sql(@"
UPDATE i
SET
    i.[DiscountAmount] = o.[DiscountAmount],
    i.[ShippingAmount] = o.[ShippingCost],
    i.[SubTotalAmount] = o.[TotalAmount] + o.[DiscountAmount] - o.[ShippingCost]
FROM [Invoice] i
INNER JOIN [Order] o ON o.[OrderId] = i.[OrderId]
WHERE i.[TaxAmount] = 0
  AND i.[DiscountAmount] = 0
  AND i.[TotalAmount] = o.[TotalAmount]
  AND o.[TotalAmount] + o.[DiscountAmount] - o.[ShippingCost] >= 0;

UPDATE i
SET
    i.[Status] = 3,
    i.[CancelledAtUtc] = COALESCE(o.[CancelledAtUtc], i.[ModifiedOn])
FROM [Invoice] i
INNER JOIN [Order] o ON o.[OrderId] = i.[OrderId]
WHERE o.[Status] = 4 AND i.[Status] IN (0, 2);

UPDATE i
SET
    i.[Status] = 4,
    i.[CreditedAmount] = i.[TotalAmount],
    i.[CreditedAtUtc] = COALESCE(o.[CancelledAtUtc], i.[ModifiedOn])
FROM [Invoice] i
INNER JOIN [Order] o ON o.[OrderId] = i.[OrderId]
WHERE o.[Status] IN (4, 5) AND i.[Status] = 1;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Restore Credited (4) statuses back to Paid (1) before removing Batch 74 columns.
            migrationBuilder.Sql(@"
UPDATE [Invoice]
SET [Status] = 1
WHERE [Status] = 4;
");

            migrationBuilder.DropColumn(
                name: "CancellationOrCreditReason",
                table: "Invoice");

            migrationBuilder.DropColumn(
                name: "CancelledAtUtc",
                table: "Invoice");

            migrationBuilder.DropColumn(
                name: "CreditedAmount",
                table: "Invoice");

            migrationBuilder.DropColumn(
                name: "CreditedAtUtc",
                table: "Invoice");

            migrationBuilder.DropColumn(
                name: "IsOfficialInvoice",
                table: "Invoice");

            migrationBuilder.DropColumn(
                name: "ReceiptSequenceNumber",
                table: "Invoice");

            migrationBuilder.DropColumn(
                name: "ShippingAmount",
                table: "Invoice");

            migrationBuilder.DropColumn(
                name: "VatAmount",
                table: "Invoice");

            migrationBuilder.DropColumn(
                name: "VatRate",
                table: "Invoice");

            migrationBuilder.DropSequence(
                name: "OrderReceiptSequence",
                schema: "dbo");
        }
    }
}
