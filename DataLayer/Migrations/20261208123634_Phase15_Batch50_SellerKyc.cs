using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataLayer.Migrations
{
    /// <inheritdoc />
    public partial class Phase15_Batch50_SellerKyc : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DestinationSheba",
                table: "SellerPayout",
                type: "nvarchar(26)",
                maxLength: 26,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BusinessPhone",
                table: "Seller",
                type: "nvarchar(11)",
                maxLength: 11,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CompanyId",
                table: "Seller",
                type: "nvarchar(11)",
                maxLength: 11,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EconomicCode",
                table: "Seller",
                type: "nvarchar(12)",
                maxLength: 12,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "KycReviewNote",
                table: "Seller",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "KycReviewedAtUtc",
                table: "Seller",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "KycReviewedByUserId",
                table: "Seller",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "KycStatus",
                table: "Seller",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "KycSubmittedAtUtc",
                table: "Seller",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LegalType",
                table: "Seller",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "NationalId",
                table: "Seller",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            // Batch 50: فروشندگانی که پیش از این batch تأیید شده بودند «ApprovedLegacy» می‌شوند؛
            // پیش از نخستین تسویه باید شبا ثبت کنند و KYC دوباره بررسی شود.
            migrationBuilder.Sql("UPDATE [Seller] SET [KycStatus] = 5 WHERE [Status] = 1;");

            migrationBuilder.CreateTable(
                name: "SellerBankAccount",
                columns: table => new
                {
                    SellerBankAccountId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SellerId = table.Column<int>(type: "int", nullable: false),
                    Sheba = table.Column<string>(type: "nvarchar(26)", maxLength: 26, nullable: false),
                    HolderName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    IsVerified = table.Column<bool>(type: "bit", nullable: false),
                    VerifiedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<int>(type: "int", nullable: true),
                    ModifiedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedById = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SellerBankAccount", x => x.SellerBankAccountId);
                    table.ForeignKey(
                        name: "FK_SellerBankAccount_Seller_SellerId",
                        column: x => x.SellerId,
                        principalTable: "Seller",
                        principalColumn: "SellerId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SellerBankAccount_SellerId",
                table: "SellerBankAccount",
                column: "SellerId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SellerBankAccount");

            migrationBuilder.DropColumn(
                name: "DestinationSheba",
                table: "SellerPayout");

            migrationBuilder.DropColumn(
                name: "BusinessPhone",
                table: "Seller");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                table: "Seller");

            migrationBuilder.DropColumn(
                name: "EconomicCode",
                table: "Seller");

            migrationBuilder.DropColumn(
                name: "KycReviewNote",
                table: "Seller");

            migrationBuilder.DropColumn(
                name: "KycReviewedAtUtc",
                table: "Seller");

            migrationBuilder.DropColumn(
                name: "KycReviewedByUserId",
                table: "Seller");

            migrationBuilder.DropColumn(
                name: "KycStatus",
                table: "Seller");

            migrationBuilder.DropColumn(
                name: "KycSubmittedAtUtc",
                table: "Seller");

            migrationBuilder.DropColumn(
                name: "LegalType",
                table: "Seller");

            migrationBuilder.DropColumn(
                name: "NationalId",
                table: "Seller");
        }
    }
}
