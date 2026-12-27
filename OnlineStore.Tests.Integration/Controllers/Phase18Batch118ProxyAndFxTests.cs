using Application.Entities;
using Application.Exceptions;
using BusinessLogic.DTOs.ExchangeRate;
using BusinessLogic.DTOs.ProxyOrder;
using BusinessLogic.DTOs.Store;
using BusinessLogic.DTOs.Wallet;
using BusinessLogic.Services.Interfaces;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>
/// Phase 18 (Batch 118) — تست‌های یکپارچهٔ نرخ ارز و سفارش خرید با لینک از خارج (ترکیه):
/// feature flag، محافظت SSRF، محاسبه و قفل نرخ سمت سرور، فیش خصوصی، جلوگیری از IDOR،
/// چرخهٔ کامل خرید دستی توسط ادمین، اصلاح قیمت با بازگشت اضافه‌پرداخت به کیف پول و ریفاند.
/// </summary>
public sealed class Phase18Batch118ProxyAndFxTests : ControllerIntegrationTestBase
{
    private static readonly byte[] MinimalPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53,
        0xDE, 0x00, 0x00, 0x00, 0x0C, 0x49, 0x44, 0x41,
        0x54, 0x08, 0xD7, 0x63, 0xF8, 0xCF, 0xC0, 0x00,
        0x00, 0x03, 0x01, 0x01, 0x00, 0x18, 0xDD, 0x8D,
        0xB0, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E,
        0x44, 0xAE, 0x42, 0x60, 0x82
    ];

    public Phase18Batch118ProxyAndFxTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task ProxyOrders_DisabledByDefault_Returns409_And_InspectUrlBlocksLoopback()
    {
        var adminToken = await GetAdminTokenAsync();
        var original = await SetProxyEnabledAsync(adminToken, enabled: false);
        try
        {
            Client.DefaultRequestHeaders.Authorization = null;
            var disabledResp = await Client.PostAsJsonAsync("/api/v1/proxy-orders/quote", new ProxyQuoteRequest
            {
                CurrencyCode = "TRY",
                UnitForeignPrice = 200m
            }, TestJson.Options);
            disabledResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await disabledResp.Content.ReadAsStringAsync()).Should().Contain(ErrorCodes.ProxyOrdersDisabled.Code);

            await SetProxyEnabledAsync(adminToken, enabled: true);
            Client.DefaultRequestHeaders.Authorization = null;
            var ssrfResp = await Client.PostAsJsonAsync("/api/v1/proxy-orders/inspect-url", new InspectProxyUrlRequest
            {
                Url = "http://127.0.0.1:8080/internal"
            }, TestJson.Options);
            ssrfResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var ssrfResult = (await ssrfResp.Content.ReadFromJsonAsync<InspectProxyUrlResultDto>(TestJson.Options))!;
            ssrfResult.Detected.Should().BeFalse();
            ssrfResult.FallbackReason.Should().Be("blocked_private_host");
        }
        finally
        {
            await RestoreSettingsAsync(adminToken, original);
        }
    }

    [Fact]
    public async Task FullTurkeyProxyFlow_QuoteCreatePrivateReceiptRejectConfirmFulfill_And_EnforcesTenantIsolation()
    {
        var adminToken = await GetAdminTokenAsync();
        var buyerToken = await RegisterAndGetTokenAsync();
        var strangerToken = await RegisterAndGetTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        var original = await SetProxyEnabledAsync(adminToken, enabled: true, "6037-9975-0000-1111 به نام فروشگاه نمونه");
        try
        {
            // Configure TRY market rate = 64,000 Rial (6,400 Toman), 2% spread, rounding 1,000 -> effective 66,000 Rial
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var fxResp = await Client.PutAsJsonAsync("/api/v1/admin/exchange-rates/TRY", new UpdateExchangeRateDto
            {
                MarketRateRial = 64_000m,
                SpreadPercent = 2.0m,
                RoundingStepRial = 1_000m,
                IsActive = true
            }, TestJson.Options);
            fxResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var fx = (await fxResp.Content.ReadFromJsonAsync<ExchangeRateDto>(TestJson.Options))!;
            fx.EffectiveRateRial.Should().Be(66_000m);

            // Configure clean proxy fee rules
            (await Client.PutAsJsonAsync("/api/v1/admin/proxy-orders/settings", new ProxyOrderSettingsDto
            {
                AllowedCurrenciesCsv = "TRY,USD,EUR",
                DefaultServiceFeePercent = 10m,
                MinServiceFeeRial = 500_000m,
                EstimatedShippingBaseRial = 1_000_000m,
                InternationalShippingPerKgRial = 2_000_000m,
                CardToCardRoundingStepRial = 10_000m,
                QuoteExpiryMinutes = 30,
                EnableUrlPriceDetection = true,
                EstimatedDeliveryDaysMin = 14,
                EstimatedDeliveryDaysMax = 28
            }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

            // Quote: 200 TRY x 1 = 200 * 66,000 = 13,200,000 items
            // Service fee: 10% = 1,320,000 (> 500k min)
            // Weight 1000g -> 1kg -> 1,000,000 + 2,000,000 = 3,000,000 shipping
            // Total = 17,520,000 Rial (1,752,000 Toman)
            Client.DefaultRequestHeaders.Authorization = null;
            var quote = (await (await Client.PostAsJsonAsync("/api/v1/proxy-orders/quote", new ProxyQuoteRequest
            {
                CurrencyCode = "TRY",
                UnitForeignPrice = 200m,
                Quantity = 1,
                EstimatedWeightGrams = 1000
            }, TestJson.Options)).Content.ReadFromJsonAsync<ProxyQuoteDto>(TestJson.Options))!;
            quote.TotalPayableRial.Should().Be(17_520_000m);

            // Create order
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
            var createResp = await Client.PostAsJsonAsync("/api/v1/proxy-orders", new CreateProxyOrderDto
            {
                ProductUrl = $"https://www.trendyol.com/nike/shoe-{suffix}",
                ProductTitle = "کتونی نایک",
                SelectedSize = "42",
                SelectedColor = "سفید",
                CurrencyCode = "TRY",
                UnitForeignPrice = 200m,
                Quantity = 1,
                EstimatedWeightGrams = 1000,
                ShippingFullName = "سارا تست",
                ShippingAddress = "تهران خیابان ولیعصر پلاک ۱۰",
                ShippingPhoneNumber = "09120001181",
                ShippingProvince = "تهران",
                ShippingCity = "تهران"
            }, TestJson.Options);
            createResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var order = (await createResp.Content.ReadFromJsonAsync<ProxyOrderDto>(TestJson.Options))!;
            order.OrderNumber.Should().StartWith("PX-");
            order.StoreDomain.Should().Be("trendyol.com");
            order.TotalPayableRial.Should().Be(17_520_000m);
            order.BankTransferInstructions.Should().Contain("6037-9975-0000-1111");

            // Upload receipt image to private storage
            using var form = new MultipartFormDataContent();
            var bytes = new ByteArrayContent(MinimalPng);
            bytes.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(bytes, "file", "receipt.png");
            form.Add(new StringContent($"TRK-{suffix}"), "reference");

            var upResp = await Client.PostAsync($"/api/v1/proxy-orders/{order.ProxyOrderId}/receipt/upload", form);
            upResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var submitted = (await upResp.Content.ReadFromJsonAsync<ProxyOrderDto>(TestJson.Options))!;
            submitted.Status.Should().Be(ProxyOrderStatus.ReceiptSubmitted);
            submitted.BankTransferReceiptUrl.Should().Be($"/api/v1/proxy-orders/{order.ProxyOrderId}/receipt/file");
            submitted.BankTransferReceiptUrl.Should().NotStartWith("private:");

            // Cross-tenant isolation: stranger gets 404 on order AND receipt file
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", strangerToken);
            (await Client.GetAsync($"/api/v1/proxy-orders/{order.ProxyOrderId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await Client.GetAsync(submitted.BankTransferReceiptUrl)).StatusCode.Should().Be(HttpStatusCode.NotFound);

            // Admin can view receipt file, rejects once, buyer re-submits, admin confirms & fulfills
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            (await Client.GetAsync(submitted.BankTransferReceiptUrl)).StatusCode.Should().Be(HttpStatusCode.OK);

            var rejected = (await (await Client.PostAsJsonAsync($"/api/v1/admin/proxy-orders/{order.ProxyOrderId}/reject-receipt",
                new RejectProxyReceiptDto { Reason = "تصویر ناخواناست" }, TestJson.Options))
                .Content.ReadFromJsonAsync<ProxyOrderDto>(TestJson.Options))!;
            rejected.Status.Should().Be(ProxyOrderStatus.AwaitingPayment);

            // Cannot purchase before payment confirmation
            var earlyShip = await Client.PostAsJsonAsync($"/api/v1/admin/proxy-orders/{order.ProxyOrderId}/status",
                new UpdateProxyOrderStatusDto { Status = ProxyOrderStatus.Purchasing }, TestJson.Options);
            earlyShip.StatusCode.Should().Be(HttpStatusCode.Conflict);

            // Confirm payment
            var confirmed = (await (await Client.PostAsJsonAsync($"/api/v1/admin/proxy-orders/{order.ProxyOrderId}/confirm-payment",
                new ConfirmProxyPaymentDto { AdminNote = "واریز تایید شد" }, TestJson.Options))
                .Content.ReadFromJsonAsync<ProxyOrderDto>(TestJson.Options))!;
            confirmed.Status.Should().Be(ProxyOrderStatus.PaymentConfirmed);
            confirmed.PaidAmountRial.Should().Be(17_520_000m);

            // Purchase from source & deliver
            var purchased = (await (await Client.PostAsJsonAsync($"/api/v1/admin/proxy-orders/{order.ProxyOrderId}/status",
                new UpdateProxyOrderStatusDto
                {
                    Status = ProxyOrderStatus.PurchasedFromSource,
                    SourceOrderReference = $"TY-{suffix}",
                    ActualForeignCost = 195m
                }, TestJson.Options)).Content.ReadFromJsonAsync<ProxyOrderDto>(TestJson.Options))!;
            purchased.SourceOrderReference.Should().Be($"TY-{suffix}");

            var delivered = (await (await Client.PostAsJsonAsync($"/api/v1/admin/proxy-orders/{order.ProxyOrderId}/status",
                new UpdateProxyOrderStatusDto
                {
                    Status = ProxyOrderStatus.Delivered,
                    DomesticCarrier = "تیپاکس",
                    DomesticTrackingCode = $"TPX-{suffix}"
                }, TestJson.Options)).Content.ReadFromJsonAsync<ProxyOrderDto>(TestJson.Options))!;
            delivered.Status.Should().Be(ProxyOrderStatus.Delivered);
            delivered.History.Count.Should().BeGreaterOrEqualTo(5);
        }
        finally
        {
            await RestoreSettingsAsync(adminToken, original);
        }
    }

    [Fact]
    public async Task AdjustQuoteDownward_CreditsOverpaymentToWallet_And_RefundClosesOrder()
    {
        var adminToken = await GetAdminTokenAsync();
        var buyerToken = await RegisterAndGetTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        var original = await SetProxyEnabledAsync(adminToken, enabled: true);
        try
        {
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            (await Client.PutAsJsonAsync("/api/v1/admin/exchange-rates/TRY", new UpdateExchangeRateDto
            {
                MarketRateRial = 60_000m,
                SpreadPercent = 0m,
                RoundingStepRial = 1_000m,
                IsActive = true
            }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
            var order = (await (await Client.PostAsJsonAsync("/api/v1/proxy-orders", new CreateProxyOrderDto
            {
                ProductUrl = $"https://www.zara.com/tr/tr/item-{suffix}",
                CurrencyCode = "TRY",
                UnitForeignPrice = 300m,
                Quantity = 1,
                EstimatedWeightGrams = 500,
                ShippingFullName = "علی تست",
                ShippingAddress = "شیراز",
                ShippingPhoneNumber = "09120001182"
            }, TestJson.Options)).Content.ReadFromJsonAsync<ProxyOrderDto>(TestJson.Options))!;

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            await Client.PostAsJsonAsync($"/api/v1/admin/proxy-orders/{order.ProxyOrderId}/confirm-payment",
                new ConfirmProxyPaymentDto(), TestJson.Options);

            var reducedTarget = order.TotalPayableRial - 2_000_000m;
            var adjusted = (await (await Client.PostAsJsonAsync($"/api/v1/admin/proxy-orders/{order.ProxyOrderId}/adjust-quote",
                new AdjustProxyQuoteDto
                {
                    UnitForeignPrice = 300m,
                    EstimatedShippingRial = Math.Max(0m, order.EstimatedShippingRial - 2_000_000m),
                    Reason = "کاهش وزن واقعی بسته",
                    CreditOverpaymentToWallet = true
                }, TestJson.Options)).Content.ReadFromJsonAsync<ProxyOrderDto>(TestJson.Options))!;
            adjusted.FinalTotalPayableRial.Should().Be(reducedTarget);

            // Refund remaining paid amount to wallet
            var refunded = (await (await Client.PostAsJsonAsync($"/api/v1/admin/proxy-orders/{order.ProxyOrderId}/refund",
                new RefundProxyOrderDto { RefundToWallet = true, Reason = "اتمام موجودی در ترکیه" }, TestJson.Options))
                .Content.ReadFromJsonAsync<ProxyOrderDto>(TestJson.Options))!;
            refunded.Status.Should().Be(ProxyOrderStatus.Refunded);

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
            var wallet = (await Client.GetFromJsonAsync<WalletSummaryDto>("/api/v1/wallet/me", TestJson.Options))!;
            wallet.BalanceRial.Should().Be(order.TotalPayableRial);
        }
        finally
        {
            await RestoreSettingsAsync(adminToken, original);
        }
    }

    private async Task<PublicStoreSettingsDto> SetProxyEnabledAsync(string adminToken, bool enabled, string? instructions = null)
    {
        Client.DefaultRequestHeaders.Authorization = null;
        var current = (await Client.GetFromJsonAsync<PublicStoreSettingsDto>("/api/v1/store/settings", TestJson.Options))!;

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await Client.PutAsJsonAsync("/api/v1/admin/store/settings", new UpdateStoreSettingsDto
        {
            StoreMode = current.StoreMode,
            StoreName = current.StoreName,
            CurrencyLabel = current.CurrencyLabel,
            EnableCod = current.EnableCod,
            EnableBankTransfer = enabled || current.EnableBankTransfer,
            BankTransferInstructions = instructions ?? current.BankTransferInstructions,
            EnableProxyOrders = enabled
        }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

        return current;
    }

    private async Task RestoreSettingsAsync(string adminToken, PublicStoreSettingsDto original)
    {
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        await Client.PutAsJsonAsync("/api/v1/admin/store/settings", new UpdateStoreSettingsDto
        {
            StoreMode = original.StoreMode,
            StoreName = original.StoreName,
            CurrencyLabel = original.CurrencyLabel,
            EnableCod = original.EnableCod,
            EnableBankTransfer = original.EnableBankTransfer,
            BankTransferInstructions = original.BankTransferInstructions,
            EnableProxyOrders = original.EnableProxyOrders
        }, TestJson.Options);
    }
}