using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataLayer.Migrations
{
    /// <summary>
    /// Batch 61 (S3، S9، PM-02): پاک‌سازی محصول.
    /// قیمت به جدول پشتیبان منتقل و از محصول حذف می‌شود؛ بارکد به واریانت پیش‌فرض و تصویر شاخص به گالری
    /// منتقل می‌شود؛ اسلاگ یکتای سئو از نام پر می‌شود. تاریخ انقضا حذف می‌شود.
    /// </summary>
    public partial class Phase15_Batch61_ProductCleanup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ۱) پشتیبان قیمت، پیش از حذف ستون (برای بازگشت و حسابرسی).
            migrationBuilder.Sql(
                """
                IF OBJECT_ID(N'[ProductPriceBackup]', N'U') IS NULL
                BEGIN
                    CREATE TABLE [ProductPriceBackup]
                    (
                        [ProductId] int NOT NULL CONSTRAINT [PK_ProductPriceBackup] PRIMARY KEY,
                        [Price] decimal(18,2) NOT NULL
                    );
                END;

                INSERT INTO [ProductPriceBackup] ([ProductId], [Price])
                SELECT [ProductId], [Price] FROM [Product];
                """);

            // ۲) بارکد محصول به واریانت پیش‌فرض (قدیمی‌ترین واریانت) منتقل می‌شود.
            migrationBuilder.Sql(
                """
                UPDATE pv
                SET pv.[Barcode] = p.[Barcode]
                FROM [ProductVariant] pv
                INNER JOIN [Product] p ON p.[ProductId] = pv.[ProductId]
                WHERE p.[Barcode] IS NOT NULL
                  AND p.[Barcode] <> N''
                  AND pv.[Barcode] IS NULL
                  AND pv.[VariantId] =
                      (SELECT MIN(v2.[VariantId]) FROM [ProductVariant] v2 WHERE v2.[ProductId] = p.[ProductId]);
                """);

            // ۳) تصویر شاخص محصول به گالری منتقل می‌شود.
            migrationBuilder.Sql(
                """
                INSERT INTO [ProductImage]
                    ([ProductId], [Url], [Alt], [SortOrder], [IsPrimary], [CreatedOn], [CreatedById], [ModifiedOn], [ModifiedById])
                SELECT
                    p.[ProductId],
                    p.[ImageUrl],
                    NULL,
                    0,
                    CASE WHEN EXISTS
                        (SELECT 1 FROM [ProductImage] pi WHERE pi.[ProductId] = p.[ProductId] AND pi.[IsPrimary] = 1)
                        THEN CAST(0 AS bit) ELSE CAST(1 AS bit) END,
                    SYSUTCDATETIME(),
                    NULL,
                    SYSUTCDATETIME(),
                    NULL
                FROM [Product] p
                WHERE p.[ImageUrl] IS NOT NULL
                  AND p.[ImageUrl] <> N''
                  AND NOT EXISTS
                      (SELECT 1 FROM [ProductImage] pi WHERE pi.[ProductId] = p.[ProductId] AND pi.[Url] = p.[ImageUrl]);
                """);

            // ۴) اسلاگ: ابتدا تهی‌پذیر اضافه و از نام پر می‌شود، سپس یکتا و غیرتهی می‌شود.
            migrationBuilder.AddColumn<string>(
                name: "Slug",
                table: "Product",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE [Product]
                SET [Slug] = LEFT(
                    REPLACE(REPLACE(REPLACE(LTRIM(RTRIM([Name])), N' ', N'-'), N'/', N'-'), N'.', N'-'),
                    120);

                UPDATE [Product]
                SET [Slug] = N'product-' + CAST([ProductId] AS nvarchar(20))
                WHERE [Slug] IS NULL OR [Slug] = N'';

                ;WITH duplicates AS
                (
                    SELECT [ProductId], [Slug],
                           ROW_NUMBER() OVER (PARTITION BY [Slug] ORDER BY [ProductId]) AS rn
                    FROM [Product]
                )
                UPDATE p
                SET p.[Slug] = LEFT(p.[Slug], 80) + N'-' + REPLACE(CAST(NEWID() AS nvarchar(36)), N'-', N'')
                FROM [Product] p
                INNER JOIN duplicates d ON d.[ProductId] = p.[ProductId]
                WHERE d.rn > 1;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "Slug",
                table: "Product",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(120)",
                oldMaxLength: 120,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Product_Slug",
                table: "Product",
                column: "Slug",
                unique: true);

            // ۵) حذف ستون‌های قدیمی.
            migrationBuilder.DropIndex(
                name: "IX_Product_Barcode",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "Barcode",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "ExpirationDate",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "ImageUrl",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "Price",
                table: "Product");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Product_Slug",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "Slug",
                table: "Product");

            // قیمت از جدول پشتیبان برمی‌گردد؛ ردیف‌های تازه ۰ می‌گیرند.
            migrationBuilder.AddColumn<decimal>(
                name: "Price",
                table: "Product",
                type: "decimal(18,2)",
                nullable: true,
                defaultValue: 0m);

            migrationBuilder.Sql(
                """
                UPDATE p
                SET p.[Price] = b.[Price]
                FROM [Product] p
                INNER JOIN [ProductPriceBackup] b ON b.[ProductId] = p.[ProductId];

                UPDATE [Product] SET [Price] = 0 WHERE [Price] IS NULL;
                """);

            migrationBuilder.AlterColumn<decimal>(
                name: "Price",
                table: "Product",
                type: "decimal(18,2)",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Barcode",
                table: "Product",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ExpirationDate",
                table: "Product",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ImageUrl",
                table: "Product",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            // بارکد و تصویر از واریانت/گالری بازگردانده می‌شوند (تاریخ انقضا داده‌ای برای بازگشت ندارد).
            migrationBuilder.Sql(
                """
                UPDATE p
                SET p.[Barcode] =
                    (SELECT TOP (1) v.[Barcode]
                     FROM [ProductVariant] v
                     WHERE v.[ProductId] = p.[ProductId]
                     ORDER BY v.[VariantId])
                FROM [Product] p;

                UPDATE p
                SET p.[ImageUrl] =
                    (SELECT TOP (1) pi.[Url]
                     FROM [ProductImage] pi
                     WHERE pi.[ProductId] = p.[ProductId]
                     ORDER BY CASE WHEN pi.[IsPrimary] = 1 THEN 0 ELSE 1 END, pi.[SortOrder], pi.[ProductImageId])
                FROM [Product] p;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Product_Barcode",
                table: "Product",
                column: "Barcode",
                unique: true,
                filter: "[Barcode] IS NOT NULL");

            migrationBuilder.Sql("DROP TABLE IF EXISTS [ProductPriceBackup];");
        }
    }
}