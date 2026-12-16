using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataLayer.Migrations
{
    /// <inheritdoc />
    public partial class Phase16_Batch97_RichCatalogVariantImagesAndPricing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "CompareAtPrice",
                table: "SellerProduct",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SaleEndsAtUtc",
                table: "SellerProduct",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SaleStartsAtUtc",
                table: "SellerProduct",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "HeightCm",
                table: "ProductVariant",
                type: "decimal(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LengthCm",
                table: "ProductVariant",
                type: "decimal(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WeightGrams",
                table: "ProductVariant",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "WidthCm",
                table: "ProductVariant",
                type: "decimal(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VariantId",
                table: "ProductImage",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FullDescription",
                table: "Product",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MetaDescription",
                table: "Product",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MetaTitle",
                table: "Product",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NormalizedSearchText",
                table: "Product",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShortDescription",
                table: "Product",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SizeGuideOrSpecJson",
                table: "Product",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductImage_VariantId",
                table: "ProductImage",
                column: "VariantId");

            migrationBuilder.AddForeignKey(
                name: "FK_ProductImage_ProductVariant_VariantId",
                table: "ProductImage",
                column: "VariantId",
                principalTable: "ProductVariant",
                principalColumn: "VariantId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ProductImage_ProductVariant_VariantId",
                table: "ProductImage");

            migrationBuilder.DropIndex(
                name: "IX_ProductImage_VariantId",
                table: "ProductImage");

            migrationBuilder.DropColumn(
                name: "CompareAtPrice",
                table: "SellerProduct");

            migrationBuilder.DropColumn(
                name: "SaleEndsAtUtc",
                table: "SellerProduct");

            migrationBuilder.DropColumn(
                name: "SaleStartsAtUtc",
                table: "SellerProduct");

            migrationBuilder.DropColumn(
                name: "HeightCm",
                table: "ProductVariant");

            migrationBuilder.DropColumn(
                name: "LengthCm",
                table: "ProductVariant");

            migrationBuilder.DropColumn(
                name: "WeightGrams",
                table: "ProductVariant");

            migrationBuilder.DropColumn(
                name: "WidthCm",
                table: "ProductVariant");

            migrationBuilder.DropColumn(
                name: "VariantId",
                table: "ProductImage");

            migrationBuilder.DropColumn(
                name: "FullDescription",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "MetaDescription",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "MetaTitle",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "NormalizedSearchText",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "ShortDescription",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "SizeGuideOrSpecJson",
                table: "Product");
        }
    }
}
