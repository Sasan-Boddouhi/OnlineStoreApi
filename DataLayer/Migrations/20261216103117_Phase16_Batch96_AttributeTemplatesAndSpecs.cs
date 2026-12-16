using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataLayer.Migrations
{
    /// <inheritdoc />
    public partial class Phase16_Batch96_AttributeTemplatesAndSpecs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AttributeDefinitionId",
                table: "ProductAttributeValue",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AttributeOptionId",
                table: "ProductAttributeValue",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AttributeDefinition",
                columns: table => new
                {
                    AttributeDefinitionId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    DataType = table.Column<int>(type: "int", nullable: false),
                    Unit = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    IsFilterable = table.Column<bool>(type: "bit", nullable: false),
                    IsVariantAxis = table.Column<bool>(type: "bit", nullable: false),
                    IsSearchable = table.Column<bool>(type: "bit", nullable: false),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<int>(type: "int", nullable: true),
                    ModifiedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedById = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttributeDefinition", x => x.AttributeDefinitionId);
                });

            migrationBuilder.CreateTable(
                name: "AttributeOption",
                columns: table => new
                {
                    AttributeOptionId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AttributeDefinitionId = table.Column<int>(type: "int", nullable: false),
                    Value = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DisplayLabel = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    ColorHex = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<int>(type: "int", nullable: true),
                    ModifiedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedById = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttributeOption", x => x.AttributeOptionId);
                    table.ForeignKey(
                        name: "FK_AttributeOption_AttributeDefinition_AttributeDefinitionId",
                        column: x => x.AttributeDefinitionId,
                        principalTable: "AttributeDefinition",
                        principalColumn: "AttributeDefinitionId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CategoryAttribute",
                columns: table => new
                {
                    CategoryId = table.Column<int>(type: "int", nullable: false),
                    AttributeDefinitionId = table.Column<int>(type: "int", nullable: false),
                    IsRequired = table.Column<bool>(type: "bit", nullable: false),
                    InheritToChildren = table.Column<bool>(type: "bit", nullable: false),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<int>(type: "int", nullable: true),
                    ModifiedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedById = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CategoryAttribute", x => new { x.CategoryId, x.AttributeDefinitionId });
                    table.ForeignKey(
                        name: "FK_CategoryAttribute_AttributeDefinition_AttributeDefinitionId",
                        column: x => x.AttributeDefinitionId,
                        principalTable: "AttributeDefinition",
                        principalColumn: "AttributeDefinitionId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CategoryAttribute_ProductCategory_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "ProductCategory",
                        principalColumn: "CategoryId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProductSpecValue",
                columns: table => new
                {
                    ProductSpecValueId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    AttributeDefinitionId = table.Column<int>(type: "int", nullable: false),
                    AttributeOptionId = table.Column<int>(type: "int", nullable: true),
                    TextValue = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    NumberValue = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    BoolValue = table.Column<bool>(type: "bit", nullable: true),
                    CreatedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<int>(type: "int", nullable: true),
                    ModifiedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedById = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductSpecValue", x => x.ProductSpecValueId);
                    table.ForeignKey(
                        name: "FK_ProductSpecValue_AttributeDefinition_AttributeDefinitionId",
                        column: x => x.AttributeDefinitionId,
                        principalTable: "AttributeDefinition",
                        principalColumn: "AttributeDefinitionId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProductSpecValue_AttributeOption_AttributeOptionId",
                        column: x => x.AttributeOptionId,
                        principalTable: "AttributeOption",
                        principalColumn: "AttributeOptionId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProductSpecValue_Product_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Product",
                        principalColumn: "ProductId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProductAttributeValue_AttributeDefinitionId",
                table: "ProductAttributeValue",
                column: "AttributeDefinitionId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductAttributeValue_AttributeOptionId",
                table: "ProductAttributeValue",
                column: "AttributeOptionId");

            migrationBuilder.CreateIndex(
                name: "IX_AttributeDefinition_Code",
                table: "AttributeDefinition",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AttributeDefinition_IsActive_IsFilterable",
                table: "AttributeDefinition",
                columns: new[] { "IsActive", "IsFilterable" });

            migrationBuilder.CreateIndex(
                name: "IX_AttributeOption_AttributeDefinitionId_Value",
                table: "AttributeOption",
                columns: new[] { "AttributeDefinitionId", "Value" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CategoryAttribute_AttributeDefinitionId",
                table: "CategoryAttribute",
                column: "AttributeDefinitionId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductSpecValue_AttributeDefinitionId_AttributeOptionId",
                table: "ProductSpecValue",
                columns: new[] { "AttributeDefinitionId", "AttributeOptionId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductSpecValue_AttributeDefinitionId_NumberValue",
                table: "ProductSpecValue",
                columns: new[] { "AttributeDefinitionId", "NumberValue" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductSpecValue_AttributeOptionId",
                table: "ProductSpecValue",
                column: "AttributeOptionId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductSpecValue_ProductId_AttributeDefinitionId",
                table: "ProductSpecValue",
                columns: new[] { "ProductId", "AttributeDefinitionId" });

            migrationBuilder.AddForeignKey(
                name: "FK_ProductAttributeValue_AttributeDefinition_AttributeDefinitionId",
                table: "ProductAttributeValue",
                column: "AttributeDefinitionId",
                principalTable: "AttributeDefinition",
                principalColumn: "AttributeDefinitionId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ProductAttributeValue_AttributeOption_AttributeOptionId",
                table: "ProductAttributeValue",
                column: "AttributeOptionId",
                principalTable: "AttributeOption",
                principalColumn: "AttributeOptionId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ProductAttributeValue_AttributeDefinition_AttributeDefinitionId",
                table: "ProductAttributeValue");

            migrationBuilder.DropForeignKey(
                name: "FK_ProductAttributeValue_AttributeOption_AttributeOptionId",
                table: "ProductAttributeValue");

            migrationBuilder.DropTable(
                name: "CategoryAttribute");

            migrationBuilder.DropTable(
                name: "ProductSpecValue");

            migrationBuilder.DropTable(
                name: "AttributeOption");

            migrationBuilder.DropTable(
                name: "AttributeDefinition");

            migrationBuilder.DropIndex(
                name: "IX_ProductAttributeValue_AttributeDefinitionId",
                table: "ProductAttributeValue");

            migrationBuilder.DropIndex(
                name: "IX_ProductAttributeValue_AttributeOptionId",
                table: "ProductAttributeValue");

            migrationBuilder.DropColumn(
                name: "AttributeDefinitionId",
                table: "ProductAttributeValue");

            migrationBuilder.DropColumn(
                name: "AttributeOptionId",
                table: "ProductAttributeValue");
        }
    }
}
