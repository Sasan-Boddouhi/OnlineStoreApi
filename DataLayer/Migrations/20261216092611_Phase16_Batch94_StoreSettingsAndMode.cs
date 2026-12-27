using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataLayer.Migrations
{
    /// <inheritdoc />
    public partial class Phase16_Batch94_StoreSettingsAndMode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsStoreDefault",
                table: "Seller",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "StoreSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    StoreMode = table.Column<int>(type: "int", nullable: false),
                    StoreName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Tagline = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    LogoUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    FaviconUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PrimaryColor = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    SecondaryColor = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    SupportPhone = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    SupportEmail = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Address = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    EnamadHtml = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    SocialLinksJson = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    SeoTitle = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    SeoDescription = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    FreeShippingThresholdRial = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: true),
                    CurrencyLabel = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<int>(type: "int", nullable: true),
                    ModifiedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedById = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoreSettings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "UX_Seller_SingleStoreDefault",
                table: "Seller",
                column: "IsStoreDefault",
                unique: true,
                filter: "[IsStoreDefault] = 1");

            // Seed singleton StoreSettings row (Id = 1, StoreMode = 1 [Marketplace] for backwards compatibility).
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [StoreSettings] WHERE [Id] = 1)
BEGIN
    DECLARE @now datetime2 = SYSUTCDATETIME();
    INSERT INTO [StoreSettings] ([Id], [StoreMode], [StoreName], [CurrencyLabel], [UpdatedAtUtc], [CreatedOn], [ModifiedOn])
    VALUES (1, 1, N'فروشگاه آنلاین', N'ریال', @now, @now, @now);
END");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StoreSettings");

            migrationBuilder.DropIndex(
                name: "UX_Seller_SingleStoreDefault",
                table: "Seller");

            migrationBuilder.DropColumn(
                name: "IsStoreDefault",
                table: "Seller");
        }
    }
}
