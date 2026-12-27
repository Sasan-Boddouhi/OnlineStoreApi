using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataLayer.Migrations
{
    /// <inheritdoc />
    public partial class Phase18_Batch118_ExchangeRatesAndProxyOrders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "EnableProxyOrders",
                table: "StoreSettings",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ExchangeRate",
                columns: table => new
                {
                    ExchangeRateId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CurrencyCode = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    DisplayNameFa = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Symbol = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    MarketRateRial = table.Column<decimal>(type: "decimal(18,0)", nullable: false),
                    SpreadPercent = table.Column<decimal>(type: "decimal(5,2)", nullable: false),
                    RoundingStepRial = table.Column<decimal>(type: "decimal(18,0)", nullable: false),
                    ManualOverrideRateRial = table.Column<decimal>(type: "decimal(18,0)", nullable: true),
                    ManualOverrideExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EffectiveRateRial = table.Column<decimal>(type: "decimal(18,0)", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    MinSafeRateRial = table.Column<decimal>(type: "decimal(18,0)", nullable: false),
                    MaxSafeRateRial = table.Column<decimal>(type: "decimal(18,0)", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    LastSyncedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastAttemptAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastSyncError = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<int>(type: "int", nullable: true),
                    ModifiedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedById = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExchangeRate", x => x.ExchangeRateId);
                });

            migrationBuilder.CreateTable(
                name: "ExchangeRateHistory",
                columns: table => new
                {
                    ExchangeRateHistoryId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CurrencyCode = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    MarketRateRial = table.Column<decimal>(type: "decimal(18,0)", nullable: false),
                    EffectiveRateRial = table.Column<decimal>(type: "decimal(18,0)", nullable: false),
                    SpreadPercent = table.Column<decimal>(type: "decimal(5,2)", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    WasManualOverride = table.Column<bool>(type: "bit", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExchangeRateHistory", x => x.ExchangeRateHistoryId);
                });

            migrationBuilder.CreateTable(
                name: "ProxyOrder",
                columns: table => new
                {
                    ProxyOrderId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderNumber = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    ProductUrl = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    StoreDomain = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    ProductTitle = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    ProductImageUrl = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    SelectedSize = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    SelectedColor = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    CustomerNotes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    EstimatedWeightGrams = table.Column<int>(type: "int", nullable: false),
                    CurrencyCode = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    UnitForeignPrice = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    LockedRateRial = table.Column<decimal>(type: "decimal(18,0)", nullable: false),
                    RateSource = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    RateLockedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    QuoteExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ItemsRial = table.Column<decimal>(type: "decimal(18,0)", nullable: false),
                    ServiceFeeRial = table.Column<decimal>(type: "decimal(18,0)", nullable: false),
                    EstimatedShippingRial = table.Column<decimal>(type: "decimal(18,0)", nullable: false),
                    TotalPayableRial = table.Column<decimal>(type: "decimal(18,0)", nullable: false),
                    FinalTotalPayableRial = table.Column<decimal>(type: "decimal(18,0)", nullable: true),
                    AdjustmentReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PaidAmountRial = table.Column<decimal>(type: "decimal(18,0)", nullable: false),
                    RefundedAmountRial = table.Column<decimal>(type: "decimal(18,0)", nullable: false),
                    BankTransferReceiptReference = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    BankTransferReceiptUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ReceiptSubmittedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PaymentConfirmedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PaymentConfirmedByUserId = table.Column<int>(type: "int", nullable: true),
                    ShippingFullName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    ShippingAddress = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    ShippingPhoneNumber = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ShippingProvince = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ShippingCity = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ShippingPostalCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    SourceOrderReference = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    ActualForeignCost = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    InternationalTrackingCode = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    DomesticCarrier = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DomesticTrackingCode = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    RefundReference = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    AdminNotes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<int>(type: "int", nullable: true),
                    ModifiedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedById = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProxyOrder", x => x.ProxyOrderId);
                    table.ForeignKey(
                        name: "FK_ProxyOrder_User_UserId",
                        column: x => x.UserId,
                        principalTable: "User",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProxyOrderSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    AllowedCurrenciesCsv = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DefaultServiceFeePercent = table.Column<decimal>(type: "decimal(5,2)", nullable: false),
                    MinServiceFeeRial = table.Column<decimal>(type: "decimal(18,0)", nullable: false),
                    EstimatedShippingBaseRial = table.Column<decimal>(type: "decimal(18,0)", nullable: false),
                    InternationalShippingPerKgRial = table.Column<decimal>(type: "decimal(18,0)", nullable: false),
                    CardToCardRoundingStepRial = table.Column<decimal>(type: "decimal(18,0)", nullable: false),
                    QuoteExpiryMinutes = table.Column<int>(type: "int", nullable: false),
                    EnableUrlPriceDetection = table.Column<bool>(type: "bit", nullable: false),
                    AllowedDomainsCsv = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    EstimatedDeliveryDaysMin = table.Column<int>(type: "int", nullable: false),
                    EstimatedDeliveryDaysMax = table.Column<int>(type: "int", nullable: false),
                    TermsAndDisclaimer = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<int>(type: "int", nullable: true),
                    ModifiedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedById = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProxyOrderSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ProxyOrderStatusHistory",
                columns: table => new
                {
                    ProxyOrderStatusHistoryId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProxyOrderId = table.Column<int>(type: "int", nullable: false),
                    FromStatus = table.Column<int>(type: "int", nullable: false),
                    ToStatus = table.Column<int>(type: "int", nullable: false),
                    ChangedByUserId = table.Column<int>(type: "int", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ChangedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProxyOrderStatusHistory", x => x.ProxyOrderStatusHistoryId);
                    table.ForeignKey(
                        name: "FK_ProxyOrderStatusHistory_ProxyOrder_ProxyOrderId",
                        column: x => x.ProxyOrderId,
                        principalTable: "ProxyOrder",
                        principalColumn: "ProxyOrderId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeRate_CurrencyCode",
                table: "ExchangeRate",
                column: "CurrencyCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeRateHistory_CurrencyCode_RecordedAtUtc",
                table: "ExchangeRateHistory",
                columns: new[] { "CurrencyCode", "RecordedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ProxyOrder_OrderNumber",
                table: "ProxyOrder",
                column: "OrderNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProxyOrder_Status_CreatedAtUtc",
                table: "ProxyOrder",
                columns: new[] { "Status", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ProxyOrder_UserId_CreatedAtUtc",
                table: "ProxyOrder",
                columns: new[] { "UserId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ProxyOrderStatusHistory_ProxyOrderId_ChangedAtUtc",
                table: "ProxyOrderStatusHistory",
                columns: new[] { "ProxyOrderId", "ChangedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExchangeRate");

            migrationBuilder.DropTable(
                name: "ExchangeRateHistory");

            migrationBuilder.DropTable(
                name: "ProxyOrderSettings");

            migrationBuilder.DropTable(
                name: "ProxyOrderStatusHistory");

            migrationBuilder.DropTable(
                name: "ProxyOrder");

            migrationBuilder.DropColumn(
                name: "EnableProxyOrders",
                table: "StoreSettings");
        }
    }
}
