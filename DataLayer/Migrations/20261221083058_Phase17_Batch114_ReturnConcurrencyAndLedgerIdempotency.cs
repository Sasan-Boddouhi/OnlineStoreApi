using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataLayer.Migrations
{
    /// <inheritdoc />
    public partial class Phase17_Batch114_ReturnConcurrencyAndLedgerIdempotency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "ReturnRequest",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddColumn<int>(
                name: "ReturnRequestId",
                table: "LedgerTransaction",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_LedgerTransaction_Kind_ReturnRequestId",
                table: "LedgerTransaction",
                columns: new[] { "Kind", "ReturnRequestId" },
                unique: true,
                filter: "[ReturnRequestId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_LedgerTransaction_Kind_ReturnRequestId",
                table: "LedgerTransaction");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "ReturnRequest");

            migrationBuilder.DropColumn(
                name: "ReturnRequestId",
                table: "LedgerTransaction");
        }
    }
}
