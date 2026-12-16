using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataLayer.Migrations
{
    /// <inheritdoc />
    public partial class Phase16_Batch95_NestedCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Depth",
                table: "ProductCategory",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "DisplayOrder",
                table: "ProductCategory",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "IconUrl",
                table: "ProductCategory",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ImageUrl",
                table: "ProductCategory",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MaterializedPath",
                table: "ProductCategory",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "MetaDescription",
                table: "ProductCategory",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MetaTitle",
                table: "ProductCategory",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ParentCategoryId",
                table: "ProductCategory",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Slug",
                table: "ProductCategory",
                type: "nvarchar(150)",
                maxLength: 150,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "CategoryId",
                table: "Product",
                type: "int",
                nullable: true);

            // Backfill existing categories with unique SEO slugs and materialized paths before creating unique index.
            migrationBuilder.Sql(@"
UPDATE [ProductCategory]
SET
    [Slug] = N'category-' + CAST([CategoryId] AS nvarchar(20)),
    [MaterializedPath] = N'/' + CAST([CategoryId] AS nvarchar(20)) + N'/',
    [Depth] = 0
WHERE [Slug] = N'' OR [MaterializedPath] = N'';

UPDATE p
SET p.[CategoryId] = sc.[CategoryId]
FROM [Product] p
INNER JOIN [ProductSubcategory] sc ON sc.[SubcategoryId] = p.[SubcategoryId]
WHERE p.[CategoryId] IS NULL;");

            migrationBuilder.CreateIndex(
                name: "IX_ProductCategory_MaterializedPath",
                table: "ProductCategory",
                column: "MaterializedPath");

            migrationBuilder.CreateIndex(
                name: "IX_ProductCategory_ParentCategoryId",
                table: "ProductCategory",
                column: "ParentCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductCategory_Slug",
                table: "ProductCategory",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Product_CategoryId",
                table: "Product",
                column: "CategoryId");

            migrationBuilder.AddForeignKey(
                name: "FK_Product_ProductCategory_CategoryId",
                table: "Product",
                column: "CategoryId",
                principalTable: "ProductCategory",
                principalColumn: "CategoryId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ProductCategory_ProductCategory_ParentCategoryId",
                table: "ProductCategory",
                column: "ParentCategoryId",
                principalTable: "ProductCategory",
                principalColumn: "CategoryId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Product_ProductCategory_CategoryId",
                table: "Product");

            migrationBuilder.DropForeignKey(
                name: "FK_ProductCategory_ProductCategory_ParentCategoryId",
                table: "ProductCategory");

            migrationBuilder.DropIndex(
                name: "IX_ProductCategory_MaterializedPath",
                table: "ProductCategory");

            migrationBuilder.DropIndex(
                name: "IX_ProductCategory_ParentCategoryId",
                table: "ProductCategory");

            migrationBuilder.DropIndex(
                name: "IX_ProductCategory_Slug",
                table: "ProductCategory");

            migrationBuilder.DropIndex(
                name: "IX_Product_CategoryId",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "Depth",
                table: "ProductCategory");

            migrationBuilder.DropColumn(
                name: "DisplayOrder",
                table: "ProductCategory");

            migrationBuilder.DropColumn(
                name: "IconUrl",
                table: "ProductCategory");

            migrationBuilder.DropColumn(
                name: "ImageUrl",
                table: "ProductCategory");

            migrationBuilder.DropColumn(
                name: "MaterializedPath",
                table: "ProductCategory");

            migrationBuilder.DropColumn(
                name: "MetaDescription",
                table: "ProductCategory");

            migrationBuilder.DropColumn(
                name: "MetaTitle",
                table: "ProductCategory");

            migrationBuilder.DropColumn(
                name: "ParentCategoryId",
                table: "ProductCategory");

            migrationBuilder.DropColumn(
                name: "Slug",
                table: "ProductCategory");

            migrationBuilder.DropColumn(
                name: "CategoryId",
                table: "Product");
        }
    }
}
