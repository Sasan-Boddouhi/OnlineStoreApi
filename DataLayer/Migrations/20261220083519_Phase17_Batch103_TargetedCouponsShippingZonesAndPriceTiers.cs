using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataLayer.Migrations
{
    /// <inheritdoc />
    public partial class Phase17_Batch103_TargetedCouponsShippingZonesAndPriceTiers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BrandId",
                table: "Coupon",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CategoryId",
                table: "Coupon",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "FirstOrderOnly",
                table: "Coupon",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "ProductId",
                table: "Coupon",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SellerProductPriceTier",
                columns: table => new
                {
                    SellerProductPriceTierId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ListingId = table.Column<int>(type: "int", nullable: false),
                    MinQuantity = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<int>(type: "int", nullable: true),
                    ModifiedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedById = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SellerProductPriceTier", x => x.SellerProductPriceTierId);
                    table.ForeignKey(
                        name: "FK_SellerProductPriceTier_SellerProduct_ListingId",
                        column: x => x.ListingId,
                        principalTable: "SellerProduct",
                        principalColumn: "ListingId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ShippingMethodZone",
                columns: table => new
                {
                    ShippingMethodZoneId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ShippingMethodId = table.Column<int>(type: "int", nullable: false),
                    ProvinceId = table.Column<int>(type: "int", nullable: false),
                    BaseCost = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    CostPerKg = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    EstimatedDays = table.Column<int>(type: "int", nullable: false),
                    IsAvailable = table.Column<bool>(type: "bit", nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<int>(type: "int", nullable: true),
                    ModifiedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedById = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShippingMethodZone", x => x.ShippingMethodZoneId);
                    table.ForeignKey(
                        name: "FK_ShippingMethodZone_Province_ProvinceId",
                        column: x => x.ProvinceId,
                        principalTable: "Province",
                        principalColumn: "ProvinceId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ShippingMethodZone_ShippingMethod_ShippingMethodId",
                        column: x => x.ShippingMethodId,
                        principalTable: "ShippingMethod",
                        principalColumn: "ShippingMethodId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Coupon_BrandId",
                table: "Coupon",
                column: "BrandId");

            migrationBuilder.CreateIndex(
                name: "IX_Coupon_CategoryId",
                table: "Coupon",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_Coupon_ProductId",
                table: "Coupon",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_SellerProductPriceTier_ListingId_MinQuantity",
                table: "SellerProductPriceTier",
                columns: new[] { "ListingId", "MinQuantity" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShippingMethodZone_ProvinceId",
                table: "ShippingMethodZone",
                column: "ProvinceId");

            migrationBuilder.CreateIndex(
                name: "IX_ShippingMethodZone_ShippingMethodId_ProvinceId",
                table: "ShippingMethodZone",
                columns: new[] { "ShippingMethodId", "ProvinceId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SellerProductPriceTier");

            migrationBuilder.DropTable(
                name: "ShippingMethodZone");

            migrationBuilder.DropIndex(
                name: "IX_Coupon_BrandId",
                table: "Coupon");

            migrationBuilder.DropIndex(
                name: "IX_Coupon_CategoryId",
                table: "Coupon");

            migrationBuilder.DropIndex(
                name: "IX_Coupon_ProductId",
                table: "Coupon");

            migrationBuilder.DropColumn(
                name: "BrandId",
                table: "Coupon");

            migrationBuilder.DropColumn(
                name: "CategoryId",
                table: "Coupon");

            migrationBuilder.DropColumn(
                name: "FirstOrderOnly",
                table: "Coupon");

            migrationBuilder.DropColumn(
                name: "ProductId",
                table: "Coupon");
        }
    }
}
