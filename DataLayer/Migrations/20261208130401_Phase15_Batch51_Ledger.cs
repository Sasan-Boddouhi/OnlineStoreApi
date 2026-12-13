using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataLayer.Migrations
{
    /// <inheritdoc />
    public partial class Phase15_Batch51_Ledger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LedgerTransaction",
                columns: table => new
                {
                    LedgerTransactionId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Kind = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    OrderId = table.Column<int>(type: "int", nullable: true),
                    PaymentId = table.Column<int>(type: "int", nullable: true),
                    SellerPayoutId = table.Column<int>(type: "int", nullable: true),
                    SellerDebtId = table.Column<int>(type: "int", nullable: true),
                    OrderSellerGroupId = table.Column<int>(type: "int", nullable: true),
                    SellerId = table.Column<int>(type: "int", nullable: true),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LedgerTransaction", x => x.LedgerTransactionId);
                });

            migrationBuilder.CreateTable(
                name: "LedgerLine",
                columns: table => new
                {
                    LedgerLineId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LedgerTransactionId = table.Column<int>(type: "int", nullable: false),
                    Account = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    SellerId = table.Column<int>(type: "int", nullable: true),
                    OrderId = table.Column<int>(type: "int", nullable: true),
                    OccurredAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Debit = table.Column<decimal>(type: "decimal(18,0)", nullable: false),
                    Credit = table.Column<decimal>(type: "decimal(18,0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LedgerLine", x => x.LedgerLineId);
                    table.ForeignKey(
                        name: "FK_LedgerLine_LedgerTransaction_LedgerTransactionId",
                        column: x => x.LedgerTransactionId,
                        principalTable: "LedgerTransaction",
                        principalColumn: "LedgerTransactionId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LedgerLine_Account_SellerId",
                table: "LedgerLine",
                columns: new[] { "Account", "SellerId" });

            migrationBuilder.CreateIndex(
                name: "IX_LedgerLine_LedgerTransactionId",
                table: "LedgerLine",
                column: "LedgerTransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_LedgerLine_OccurredAtUtc",
                table: "LedgerLine",
                column: "OccurredAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_LedgerLine_OrderId",
                table: "LedgerLine",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_LedgerTransaction_Kind_OrderSellerGroupId",
                table: "LedgerTransaction",
                columns: new[] { "Kind", "OrderSellerGroupId" },
                unique: true,
                filter: "[OrderSellerGroupId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LedgerTransaction_Kind_PaymentId",
                table: "LedgerTransaction",
                columns: new[] { "Kind", "PaymentId" },
                unique: true,
                filter: "[PaymentId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LedgerTransaction_Kind_SellerDebtId",
                table: "LedgerTransaction",
                columns: new[] { "Kind", "SellerDebtId" },
                unique: true,
                filter: "[SellerDebtId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LedgerTransaction_Kind_SellerPayoutId",
                table: "LedgerTransaction",
                columns: new[] { "Kind", "SellerPayoutId" },
                unique: true,
                filter: "[SellerPayoutId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LedgerTransaction_OccurredAtUtc",
                table: "LedgerTransaction",
                column: "OccurredAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_LedgerTransaction_OrderId",
                table: "LedgerTransaction",
                column: "OrderId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LedgerLine");

            migrationBuilder.DropTable(
                name: "LedgerTransaction");
        }
    }
}
