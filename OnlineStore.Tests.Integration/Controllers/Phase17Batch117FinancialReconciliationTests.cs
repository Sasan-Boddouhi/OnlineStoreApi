using Application.Entities;
using Application.Exceptions;
using BusinessLogic.DTOs.Analytics;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Coupon;
using BusinessLogic.DTOs.Finance;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.Payment;
using BusinessLogic.DTOs.Payout;
using BusinessLogic.DTOs.Return;
using BusinessLogic.DTOs.Store;
using BusinessLogic.DTOs.Wallet;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>
/// Phase 17 (Batch 117) — تست‌های جامع تطبیق مالی، دفتر کل، برگشت وجه ترکیبی (کیف پول + بانکی/درگاه/COD)،
/// مرجوعی جزئی متوالی، لغو بدهی فروشنده هنگام لغو تسویهٔ معلق، کسر پلکانی بدهی از چند تسویه و تطبیق آمار.
/// </summary>
public sealed class Phase17Batch117FinancialReconciliationTests : ControllerIntegrationTestBase
{
    public Phase17Batch117FinancialReconciliationTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task MixedWalletAndBankTransfer_PartialReturnExceedingBankPortion_ThenAdminReturn_NeverOverRefunds_AndBalancesLedger()
    {
        var adminToken = await GetAdminTokenAsync();
        var (buyerToken, buyerUserId) = await RegisterCustomerWithIdAsync();
        var (_, sellerUserId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        var original = await SetStoreSettingsAsync(adminToken, StoreMode.Marketplace, enableCod: false, enableBankTransfer: true);
        try
        {
            var (sellerId, listing1Id, listing2Id) = await SeedTwoItemSellerListingsAsync(sellerUserId, suffix, price1: 350_000m, price2: 150_000m, commissionRate: 10m);

            await CreditWalletAsync(buyerUserId, 200_000m, $"w-b117-mix-{suffix}");

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
            (await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listing1Id, Quantity = 1 }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listing2Id, Quantity = 1 }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

            var order = (await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
            {
                ShippingFullName = "خریدار ترکیبی",
                ShippingAddress = "تهران",
                ShippingPhoneNumber = "09120001171",
                PaymentMethod = OrderPaymentMethod.BankTransfer,
                UseWalletBalance = true
            }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options))!;

            order.TotalAmount.Should().Be(500_000m);
            order.WalletAmountUsed.Should().Be(200_000m);
            order.GatewayPayableAmount.Should().Be(300_000m);

            (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/bank-transfer/receipt",
                new SubmitBankTransferReceiptDto { Reference = $"BT-MIX-{suffix}" }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/bank-transfer/confirm",
                new ConfirmBankTransferDto { Note = "ok" }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/ship", new { }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/deliver", new { }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

            int groupId;
            int item350Id;
            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var loaded = await db.Order.Include(o => o.SellerGroups).Include(o => o.OrderItems).FirstAsync(o => o.OrderId == order.OrderId);
                groupId = loaded.SellerGroups.Single().OrderSellerGroupId;
                item350Id = loaded.OrderItems.Single(i => i.UnitPrice == 350_000m).OrderItemId;
            }

            // Partial return = 350,000 (> 300,000 bank share!) via bank refund
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
            var retReq = (await (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/return-requests", new CreateReturnRequestDto
            {
                OrderSellerGroupId = groupId,
                Reason = "آسیب کالا",
                Items = { new CreateReturnRequestItemDto { OrderItemId = item350Id, Quantity = 1m } }
            }, TestJson.Options)).Content.ReadFromJsonAsync<ReturnRequestDto>(TestJson.Options))!;

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var approved = (await (await Client.PostAsJsonAsync($"/api/v1/return-requests/{retReq.ReturnRequestId}/decision", new DecideReturnRequestDto
            {
                Approved = true,
                Items = { new ReturnDecisionItemDto { ReturnRequestItemId = retReq.Items[0].ReturnRequestItemId, Restock = true } }
            }, TestJson.Options)).Content.ReadFromJsonAsync<ReturnRequestDto>(TestJson.Options))!;
            approved.RefundAmount.Should().Be(350_000m);

            (await Client.PostAsJsonAsync($"/api/v1/return-requests/{retReq.ReturnRequestId}/refund/confirm", new ConfirmReturnRefundDto
            {
                BankReference = $"RF-MIX-{suffix}"
            }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

            // Admin full return of remainder -> wallet must get ONLY 150,000 (NOT 200,000!)
            (await Client.PostAsync($"/api/v1/orders/{order.OrderId}/return", null)).StatusCode.Should().Be(HttpStatusCode.OK);

            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var wallet = scope.ServiceProvider.GetRequiredService<IWalletService>();
                var balance = await wallet.GetBalanceAsync(buyerUserId);
                balance.Should().Be(150_000m, "350k already refunded to bank + 150k back to wallet = exact 500k order total");

                var debt = await db.SellerDebt.AsNoTracking().SingleAsync(d => d.OrderSellerGroupId == groupId);
                debt.IsSettled.Should().BeTrue();

                var payout = await db.SellerPayout.AsNoTracking().SingleAsync(p => p.OrderSellerGroupId == groupId);
                payout.Status.Should().Be(PayoutStatus.Cancelled);

                var txIds = await db.LedgerTransaction.AsNoTracking()
                    .Where(t => t.OrderId == order.OrderId || t.SellerDebtId == debt.SellerDebtId)
                    .Select(t => t.LedgerTransactionId)
                    .ToListAsync();
                var lines = await db.LedgerLine.AsNoTracking()
                    .Where(l => txIds.Contains(l.LedgerTransactionId))
                    .ToListAsync();

                lines.Sum(l => l.Debit).Should().Be(lines.Sum(l => l.Credit));
                NetBalance(lines, LedgerAccounts.SellerDebtReceivable, sellerId).Should().Be(0m);
                NetBalance(lines, LedgerAccounts.SellerPayableAvailable, sellerId).Should().Be(0m);
                NetBalance(lines, LedgerAccounts.SellerPayable, sellerId).Should().Be(0m);
                NetBalance(lines, LedgerAccounts.CustomerRefundPayable).Should().Be(0m);
            }
        }
        finally
        {
            await RestoreSettingsAsync(adminToken, original);
        }
    }

    [Fact]
    public async Task OnlineGateway_PartialReturn_ThenAdminReturn_CancelsPendingDebtInLedger_AndRequestsOnlyRemainder()
    {
        var (buyerToken, buyerUserId) = await RegisterCustomerWithIdAsync();
        var (_, sellerUserId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        int orderId;
        int groupId;
        int orderItemId;
        int paymentId;

        // Create real OnlineGateway order via Checkout + PaymentService (Initiate/Verify) + Ship/Deliver
        var (sellerId, listingId, _) = await SeedTwoItemSellerListingsAsync(sellerUserId, suffix, price1: 100_000m, price2: 50_000m, commissionRate: 10m);
        var adminToken = await GetAdminTokenAsync();

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
        (await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 2 }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
        var createdOrder = (await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
        {
            ShippingFullName = "خریدار درگاه",
            ShippingAddress = "تهران",
            ShippingPhoneNumber = "09120001172",
            PaymentMethod = OrderPaymentMethod.OnlineGateway
        }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options))!;

        orderId = createdOrder.OrderId;

        var initiation = (await (await Client.PostAsJsonAsync("/api/v1/payments/initiate", new InitiatePaymentRequest
        {
            OrderId = orderId
        }, TestJson.Options)).Content.ReadFromJsonAsync<InitiatePaymentResultDto>(TestJson.Options))!;
        paymentId = initiation.PaymentId;

        var verifyResp = await Client.PostAsync($"/api/v1/payments/verify?authority={Uri.EscapeDataString(initiation.Authority!)}", null);
        verifyResp.StatusCode.Should().Be(HttpStatusCode.OK);

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var loaded = await db.Order.Include(o => o.SellerGroups).Include(o => o.OrderItems).FirstAsync(o => o.OrderId == orderId);
            groupId = loaded.SellerGroups.Single().OrderSellerGroupId;
            orderItemId = loaded.OrderItems.Single().OrderItemId;
        }

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await Client.PostAsJsonAsync($"/api/v1/orders/{orderId}/ship", new { }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Client.PostAsJsonAsync($"/api/v1/orders/{orderId}/deliver", new { }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Partial return of 1 unit (100k refund, 90k debt)

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
        var retReq = (await (await Client.PostAsJsonAsync($"/api/v1/orders/{orderId}/return-requests", new CreateReturnRequestDto
        {
            OrderSellerGroupId = groupId,
            Reason = "نصف سفارش معیوب",
            Items = { new CreateReturnRequestItemDto { OrderItemId = orderItemId, Quantity = 1m } }
        }, TestJson.Options)).Content.ReadFromJsonAsync<ReturnRequestDto>(TestJson.Options))!;

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await Client.PostAsJsonAsync($"/api/v1/return-requests/{retReq.ReturnRequestId}/decision", new DecideReturnRequestDto
        {
            Approved = true,
            Items = { new ReturnDecisionItemDto { ReturnRequestItemId = retReq.Items[0].ReturnRequestItemId, Restock = false } }
        }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Admin full return of remainder
        (await Client.PostAsync($"/api/v1/orders/{orderId}/return", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var debt = await db.SellerDebt.AsNoTracking().SingleAsync(d => d.OrderSellerGroupId == groupId);
            debt.IsSettled.Should().BeTrue();

            var txList = await db.LedgerTransaction.AsNoTracking()
                .Include(t => t.Lines)
                .Where(t => t.OrderId == orderId || t.PaymentId == paymentId || t.SellerDebtId == debt.SellerDebtId)
                .ToListAsync();

            txList.Should().Contain(t => t.Kind == LedgerKinds.SellerDebtCancelled && t.SellerDebtId == debt.SellerDebtId);
            var refundReqTx = txList.Single(t => t.Kind == LedgerKinds.RefundRequested);
            refundReqTx.Lines.Where(l => l.Account == LedgerAccounts.CustomerRefundPayable).Sum(l => l.Credit)
                .Should().Be(100_000m, "only the remaining 100k must be requested, not the full 200k");

            var lines = txList.SelectMany(t => t.Lines).ToList();
            lines.Sum(l => l.Debit).Should().Be(lines.Sum(l => l.Credit));
            NetBalance(lines, LedgerAccounts.SellerDebtReceivable, sellerId).Should().Be(0m);
            NetBalance(lines, LedgerAccounts.SellerPayableAvailable, sellerId).Should().Be(0m);
            NetBalance(lines, LedgerAccounts.PlatformCommission).Should().Be(0m);
            NetBalance(lines, LedgerAccounts.CustomerRefundPayable).Should().Be(-200_000m); // 100k partial + 100k remainder owed to customer
        }
    }

    [Fact]
    public async Task FullWallet_TwoSequentialPartialReturns_WithShippingRefundOnLastReturn_ReconcilesExactly()
    {
        var adminToken = await GetAdminTokenAsync();
        var (buyerToken, buyerUserId) = await RegisterCustomerWithIdAsync();
        var (_, sellerUserId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        var original = await SetStoreSettingsAsync(adminToken, StoreMode.Marketplace, enableCod: false, enableBankTransfer: false);
        try
        {
            var (sellerId, listingId, _) = await SeedTwoItemSellerListingsAsync(sellerUserId, suffix, price1: 100_000m, price2: 50_000m, commissionRate: 10m);
            int shippingMethodId;
            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var method = new ShippingMethod { Name = $"WPost-{suffix}", Slug = $"wpost-{suffix}", BaseCost = 25_000m, CostPerKg = 0m, IsActive = true };
                db.ShippingMethod.Add(method);
                await db.SaveChangesAsync();
                shippingMethodId = method.ShippingMethodId;
            }

            await CreditWalletAsync(buyerUserId, 225_000m, $"w-b117-seq-{suffix}");

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
            (await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 2 }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
            var order = (await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
            {
                ShippingFullName = "خریدار کیف",
                ShippingAddress = "تهران",
                ShippingPhoneNumber = "09120001173",
                ShippingMethodId = shippingMethodId,
                PaymentMethod = OrderPaymentMethod.Wallet
            }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options))!;

            order.TotalAmount.Should().Be(225_000m);

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/ship", new { }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/deliver", new { }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

            int groupId;
            int orderItemId;
            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var o = await db.Order.Include(x => x.SellerGroups).Include(x => x.OrderItems).FirstAsync(x => x.OrderId == order.OrderId);
                groupId = o.SellerGroups.Single().OrderSellerGroupId;
                orderItemId = o.OrderItems.Single().OrderItemId;
            }

            // Return #1: 1 unit -> 100,000 auto-refunded to wallet
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
            var r1 = (await (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/return-requests", new CreateReturnRequestDto
            {
                OrderSellerGroupId = groupId,
                Reason = "مرجوعی اول",
                Items = { new CreateReturnRequestItemDto { OrderItemId = orderItemId, Quantity = 1m } }
            }, TestJson.Options)).Content.ReadFromJsonAsync<ReturnRequestDto>(TestJson.Options))!;

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var d1 = (await (await Client.PostAsJsonAsync($"/api/v1/return-requests/{r1.ReturnRequestId}/decision", new DecideReturnRequestDto
            {
                Approved = true,
                Items = { new ReturnDecisionItemDto { ReturnRequestItemId = r1.Items[0].ReturnRequestItemId, Restock = true } }
            }, TestJson.Options)).Content.ReadFromJsonAsync<ReturnRequestDto>(TestJson.Options))!;
            d1.RefundAmount.Should().Be(100_000m);
            d1.RefundReference.Should().StartWith("WALLET:");

            // Return #2: remaining 1 unit -> 100,000 + 25,000 shipping = 125,000 auto-refunded to wallet
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
            var r2 = (await (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/return-requests", new CreateReturnRequestDto
            {
                OrderSellerGroupId = groupId,
                Reason = "مرجوعی دوم",
                Items = { new CreateReturnRequestItemDto { OrderItemId = orderItemId, Quantity = 1m } }
            }, TestJson.Options)).Content.ReadFromJsonAsync<ReturnRequestDto>(TestJson.Options))!;

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var d2 = (await (await Client.PostAsJsonAsync($"/api/v1/return-requests/{r2.ReturnRequestId}/decision", new DecideReturnRequestDto
            {
                Approved = true,
                Items = { new ReturnDecisionItemDto { ReturnRequestItemId = r2.Items[0].ReturnRequestItemId, Restock = true } }
            }, TestJson.Options)).Content.ReadFromJsonAsync<ReturnRequestDto>(TestJson.Options))!;
            d2.RefundAmount.Should().Be(125_000m);
            d2.RefundReference.Should().StartWith("WALLET:");

            // Return #3 must be rejected (409)
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
            var r3Resp = await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/return-requests", new CreateReturnRequestDto
            {
                OrderSellerGroupId = groupId,
                Reason = "تکراری",
                Items = { new CreateReturnRequestItemDto { OrderItemId = orderItemId, Quantity = 1m } }
            }, TestJson.Options);
            r3Resp.StatusCode.Should().Be(HttpStatusCode.Conflict);

            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var wallet = scope.ServiceProvider.GetRequiredService<IWalletService>();
                (await wallet.GetBalanceAsync(buyerUserId)).Should().Be(225_000m);

                var freshOrder = await db.Order.AsNoTracking().FirstAsync(o => o.OrderId == order.OrderId);
                freshOrder.Status.Should().Be(OrderStatus.Returned);
                freshOrder.WalletRefunded.Should().BeTrue();

                var debtIds = await db.SellerDebt.AsNoTracking().Where(d => d.OrderSellerGroupId == groupId).Select(d => d.SellerDebtId).ToListAsync();
                var lines = await db.LedgerTransaction.AsNoTracking()
                    .Include(t => t.Lines)
                    .Where(t => t.OrderId == order.OrderId || (t.SellerDebtId != null && debtIds.Contains(t.SellerDebtId.Value)))
                    .SelectMany(t => t.Lines)
                    .ToListAsync();

                lines.Sum(l => l.Debit).Should().Be(lines.Sum(l => l.Credit));
                NetBalance(lines, LedgerAccounts.PlatformCommission).Should().Be(0m);
                NetBalance(lines, LedgerAccounts.CustomerWallet).Should().Be(0m);
                NetBalance(lines, LedgerAccounts.CustomerRefundPayable).Should().Be(0m);
                NetBalance(lines, LedgerAccounts.SellerPayableAvailable, sellerId).Should().BeGreaterOrEqualTo(-205_000m);
            }
        }
        finally
        {
            await RestoreSettingsAsync(adminToken, original);
        }
    }

    [Fact]
    public async Task SellerPayout_MultiPayoutDebtOffset_GuardsHoldBankNetAndDoublePay_AndBalancesLedger()
    {
        var adminToken = await GetAdminTokenAsync();
        var (_, sellerUserId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var baseNow = Factory.Clock.GetUtcNow().UtcDateTime;

        int sellerId;
        int payout1Id;
        int payout2Id;
        int debt1Id;
        int debt2Id;

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var ledger = scope.ServiceProvider.GetRequiredService<ILedgerService>();

            var seller = new Seller { UserId = sellerUserId, StoreName = $"Pay-{suffix}", Slug = $"pay-{suffix}", Status = SellerStatus.Approved, IsActive = true };
            db.Seller.Add(seller);
            await db.SaveChangesAsync();
            sellerId = seller.SellerId;

            var d1 = new SellerDebt { SellerId = sellerId, OriginalAmount = 40_000m, Reason = "old", CreatedAtUtc = baseNow.AddDays(-10) };
            var d2 = new SellerDebt { SellerId = sellerId, OriginalAmount = 80_000m, Reason = "new", CreatedAtUtc = baseNow.AddDays(-5) };
            db.SellerDebt.AddRange(d1, d2);

            var p1 = new SellerPayout(sellerId, null, 100_000m, baseNow.AddDays(-10), baseNow.AddDays(-8), baseNow.AddDays(3));
            var p2 = new SellerPayout(sellerId, null, 100_000m, baseNow.AddDays(-10), baseNow.AddDays(-8), baseNow.AddDays(-1));
            db.SellerPayout.AddRange(p1, p2);
            await db.SaveChangesAsync();

            // Seed balanced opening ledger credits for the two payouts and two debts
            await ledger.PostAsync(new LedgerEntry(
                "OpeningPayoutSeed",
                baseNow.AddDays(-10),
                [
                    new(LedgerAccounts.GatewayClearing, 200_000m, 0m),
                    new(LedgerAccounts.SellerPayableAvailable, 0m, 200_000m, sellerId)
                ],
                SellerId: sellerId));
            await ledger.PostSellerDebtCreatedAsync(d1);
            await ledger.PostSellerDebtCreatedAsync(d2);
            await db.SaveChangesAsync();

            payout1Id = p1.SellerPayoutId;
            payout2Id = p2.SellerPayoutId;
            debt1Id = d1.SellerDebtId;
            debt2Id = d2.SellerDebtId;
        }

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        // 1) Hold window guard
        var holdResp = await Client.PostAsJsonAsync($"/api/v1/seller-payouts/{payout1Id}/pay", new MarkPayoutPaidRequest { Reference = "H1" }, TestJson.Options);
        holdResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await holdResp.Content.ReadAsStringAsync()).Should().Contain(ErrorCodes.PayoutOnHold.Code);

        // 2) Missing verified bank account guard
        var bankResp = await Client.PostAsJsonAsync($"/api/v1/seller-payouts/{payout2Id}/pay", new MarkPayoutPaidRequest { Reference = "B1" }, TestJson.Options);
        bankResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await bankResp.Content.ReadAsStringAsync()).Should().Contain(ErrorCodes.SellerBankAccountRequired.Code);

        // Verify bank account
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var acc = new SellerBankAccount { SellerId = sellerId, Sheba = "IR820540102680020817909002", HolderName = "Test Holder" };
            acc.Verify(baseNow);
            db.SellerBankAccount.Add(acc);
            await db.SaveChangesAsync();
        }

        // 3) Net mismatch guard (100k gross - 100k offset = 0, not 50k)
        var mismatchResp = await Client.PostAsJsonAsync($"/api/v1/seller-payouts/{payout2Id}/pay",
            new MarkPayoutPaidRequest { Reference = "M1", ExpectedNetAmount = 50_000m }, TestJson.Options);
        mismatchResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await mismatchResp.Content.ReadAsStringAsync()).Should().Contain(ErrorCodes.PayoutNetChanged.Code);

        // 4) Pay payout #2 (available now): 100k gross, 100k offset (40k d1 settled + 60k d2 settled), 0 net bank
        var pay2 = (await (await Client.PostAsJsonAsync($"/api/v1/seller-payouts/{payout2Id}/pay",
            new MarkPayoutPaidRequest { Reference = "PAY-2", ExpectedNetAmount = 0m }, TestJson.Options)).Content.ReadFromJsonAsync<SellerPayoutDto>(TestJson.Options))!;
        pay2.DebtOffsetAmount.Should().Be(100_000m);
        pay2.NetAmount.Should().Be(0m);

        // 5) Double pay guard
        var dupResp = await Client.PostAsJsonAsync($"/api/v1/seller-payouts/{payout2Id}/pay", new MarkPayoutPaidRequest { Reference = "DUP" }, TestJson.Options);
        dupResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await dupResp.Content.ReadAsStringAsync()).Should().Contain("PAYOUT_INVALID_STATE");

        // Make payout #1 past hold window and pay remainder (100k gross, 20k offset d2, 80k net bank)
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE SellerPayout SET AvailableAtUtc = {baseNow.AddHours(-1)} WHERE SellerPayoutId = {payout1Id}");
        }

        var pay1 = (await (await Client.PostAsJsonAsync($"/api/v1/seller-payouts/{payout1Id}/pay",
            new MarkPayoutPaidRequest { Reference = "PAY-1", ExpectedNetAmount = 80_000m }, TestJson.Options)).Content.ReadFromJsonAsync<SellerPayoutDto>(TestJson.Options))!;
        pay1.DebtOffsetAmount.Should().Be(20_000m);
        pay1.NetAmount.Should().Be(80_000m);

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var d1 = await db.SellerDebt.AsNoTracking().SingleAsync(d => d.SellerDebtId == debt1Id);
            var d2 = await db.SellerDebt.AsNoTracking().SingleAsync(d => d.SellerDebtId == debt2Id);
            d1.IsSettled.Should().BeTrue();
            d1.SettledAmount.Should().Be(40_000m);
            d2.IsSettled.Should().BeTrue();
            d2.SettledAmount.Should().Be(80_000m);

            var lines = await db.LedgerLine.AsNoTracking().Where(l => l.SellerId == sellerId || l.Account == LedgerAccounts.Bank).ToListAsync();
            var sellerTxIds = await db.LedgerTransaction.AsNoTracking()
                .Where(t => t.SellerId == sellerId || t.SellerPayoutId == payout1Id || t.SellerPayoutId == payout2Id || t.SellerDebtId == debt1Id || t.SellerDebtId == debt2Id)
                .Select(t => t.LedgerTransactionId)
                .ToListAsync();
            var allSellerLines = await db.LedgerLine.AsNoTracking().Where(l => sellerTxIds.Contains(l.LedgerTransactionId)).ToListAsync();

            allSellerLines.Sum(l => l.Debit).Should().Be(allSellerLines.Sum(l => l.Credit));
            NetBalance(allSellerLines, LedgerAccounts.SellerDebtReceivable, sellerId).Should().Be(0m);
            NetBalance(allSellerLines, LedgerAccounts.Bank).Should().Be(-80_000m);
            NetBalance(allSellerLines, LedgerAccounts.SellerPayableAvailable, sellerId).Should().Be(-120_000m); // 120k debt waived/re-credited by SellerDebtCreated net of 200k payout
        }
    }

    [Fact]
    public async Task Marketplace_PlatformCoupon_TwoSellersDifferentWeightsAndCommissions_MatchesAnalyticsAndTrialBalance()
    {
        var adminToken = await GetAdminTokenAsync();
        var (buyerToken, buyerUserId) = await RegisterCustomerWithIdAsync();
        var (_, seller1UserId) = await RegisterCustomerWithIdAsync();
        var (_, seller2UserId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        var original = await SetStoreSettingsAsync(adminToken, StoreMode.Marketplace, enableCod: false, enableBankTransfer: true);
        try
        {
            int shippingMethodId;
            int listing1Id;
            int listing2Id;
            string couponCode = $"B117P{suffix}".ToUpperInvariant();

            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var s1 = new Seller { UserId = seller1UserId, StoreName = $"M1-{suffix}", Slug = $"m1-{suffix}", Status = SellerStatus.Approved, IsActive = true, CommissionRate = 10m };
                var s2 = new Seller { UserId = seller2UserId, StoreName = $"M2-{suffix}", Slug = $"m2-{suffix}", Status = SellerStatus.Approved, IsActive = true, CommissionRate = 15m };
                db.Seller.AddRange(s1, s2);

                var method = new ShippingMethod { Name = $"MPost-{suffix}", Slug = $"mpost-{suffix}", BaseCost = 20_000m, CostPerKg = 10_000m, IsActive = true };
                db.ShippingMethod.Add(method);

                var prod = new Product { Name = $"MProd-{suffix}", SubcategoryId = 1, Unit = UnitOfMeasurement.Piece };
                db.Product.Add(prod);
                await db.SaveChangesAsync();
                shippingMethodId = method.ShippingMethodId;

                var v1 = new ProductVariant { ProductId = prod.ProductId, Name = "L", Sku = $"ML-{suffix}", WeightGrams = 500 };
                var v2 = new ProductVariant { ProductId = prod.ProductId, Name = "H", Sku = $"MH-{suffix}", WeightGrams = 2500 };
                db.ProductVariant.AddRange(v1, v2);
                await db.SaveChangesAsync();

                var l1 = new SellerProduct { SellerId = s1.SellerId, VariantId = v1.VariantId, Price = 200_000m, Status = SellerProductStatus.Active };
                var l2 = new SellerProduct { SellerId = s2.SellerId, VariantId = v2.VariantId, Price = 300_000m, Status = SellerProductStatus.Active };
                db.SellerProduct.AddRange(l1, l2);
                await db.SaveChangesAsync();

                var wh = await db.Warehouse.FirstAsync(w => w.SellerId == null);
                db.Inventory.AddRange(new Inventory(l1.ListingId, wh.WarehouseId, 5m), new Inventory(l2.ListingId, wh.WarehouseId, 5m));
                await db.SaveChangesAsync();

                listing1Id = l1.ListingId;
                listing2Id = l2.ListingId;
            }

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            (await Client.PostAsJsonAsync("/api/v1/coupons", new CreateCouponDto
            {
                Code = couponCode,
                DiscountType = CouponDiscountType.Percentage,
                DiscountPercentage = 10m,
                IsActive = true
            }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.Created);

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
            (await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listing1Id, Quantity = 1 }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listing2Id, Quantity = 1 }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

            // Items = 500k, Discount = 50k, Shipping = (20k+10k) + (20k+30k) = 80k -> Total = 530k
            var order = (await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
            {
                ShippingFullName = "خریدار دو فروشنده",
                ShippingAddress = "تهران",
                ShippingPhoneNumber = "09120001174",
                ShippingMethodId = shippingMethodId,
                CouponCode = couponCode,
                PaymentMethod = OrderPaymentMethod.BankTransfer
            }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options))!;

            order.DiscountAmount.Should().Be(50_000m);
            order.ShippingCost.Should().Be(80_000m);
            order.TotalAmount.Should().Be(530_000m);

            (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/bank-transfer/receipt",
                new SubmitBankTransferReceiptDto { Reference = $"BT-MP-{suffix}" }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/bank-transfer/confirm",
                new ConfirmBankTransferDto { Note = "ok" }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/ship", new { }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/deliver", new { }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

            var tb = (await Client.GetFromJsonAsync<TrialBalanceDto>("/api/v1/finance/trial-balance", TestJson.Options))!;
            tb.TotalDebit.Should().Be(tb.TotalCredit);

            var overview = (await Client.GetFromJsonAsync<AdminAnalyticsOverviewDto>("/api/v1/admin/analytics/overview", TestJson.Options))!;
            overview.GrossSalesRial.Should().BeGreaterOrEqualTo(530_000m);
            overview.DiscountsTotalRial.Should().BeGreaterOrEqualTo(50_000m);
            overview.ShippingTotalRial.Should().BeGreaterOrEqualTo(80_000m);

            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var groups = await db.OrderSellerGroup.AsNoTracking().Where(g => g.OrderId == order.OrderId).ToListAsync();
                groups.Should().HaveCount(2);
                var settled = groups.Sum(g => g.SellerPayable) + groups.Sum(g => g.CommissionAmount) - groups.Sum(g => g.PlatformDiscountShare);
                settled.Should().Be(530_000m);
            }
        }
        finally
        {
            await RestoreSettingsAsync(adminToken, original);
        }
    }

    [Fact]
    public async Task Cod_MixedWithWallet_PartialReturnExceedingCod_ThenAdminReturn_ReconcilesExactly()
    {
        var adminToken = await GetAdminTokenAsync();
        var (buyerToken, buyerUserId) = await RegisterCustomerWithIdAsync();
        var (_, sellerUserId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        var original = await SetStoreSettingsAsync(adminToken, StoreMode.Marketplace, enableCod: true, enableBankTransfer: false);
        try
        {
            var (sellerId, listing1Id, listing2Id) = await SeedTwoItemSellerListingsAsync(sellerUserId, suffix, price1: 350_000m, price2: 150_000m, commissionRate: 10m);
            await CreditWalletAsync(buyerUserId, 200_000m, $"w-b117-cod-{suffix}");

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
            (await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listing1Id, Quantity = 1 }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listing2Id, Quantity = 1 }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

            var order = (await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
            {
                ShippingFullName = "خریدار COD",
                ShippingAddress = "تهران",
                ShippingPhoneNumber = "09120001175",
                PaymentMethod = OrderPaymentMethod.CashOnDelivery,
                UseWalletBalance = true
            }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options))!;

            order.TotalAmount.Should().Be(500_000m);
            order.WalletAmountUsed.Should().Be(200_000m);
            order.GatewayPayableAmount.Should().Be(300_000m);

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/ship", new { }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/deliver", new { }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

            int groupId;
            int item350Id;
            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var loaded = await db.Order.Include(o => o.SellerGroups).Include(o => o.OrderItems).FirstAsync(o => o.OrderId == order.OrderId);
                loaded.PaidAtUtc.Should().NotBeNull();
                groupId = loaded.SellerGroups.Single().OrderSellerGroupId;
                item350Id = loaded.OrderItems.Single(i => i.UnitPrice == 350_000m).OrderItemId;
            }

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
            var retReq = (await (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/return-requests", new CreateReturnRequestDto
            {
                OrderSellerGroupId = groupId,
                Reason = "مرجوعی COD",
                Items = { new CreateReturnRequestItemDto { OrderItemId = item350Id, Quantity = 1m } }
            }, TestJson.Options)).Content.ReadFromJsonAsync<ReturnRequestDto>(TestJson.Options))!;

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            (await Client.PostAsJsonAsync($"/api/v1/return-requests/{retReq.ReturnRequestId}/decision", new DecideReturnRequestDto
            {
                Approved = true,
                Items = { new ReturnDecisionItemDto { ReturnRequestItemId = retReq.Items[0].ReturnRequestItemId, Restock = true } }
            }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await Client.PostAsJsonAsync($"/api/v1/return-requests/{retReq.ReturnRequestId}/refund/confirm", new ConfirmReturnRefundDto
            {
                BankReference = $"RF-COD-{suffix}"
            }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

            (await Client.PostAsync($"/api/v1/orders/{order.OrderId}/return", null)).StatusCode.Should().Be(HttpStatusCode.OK);

            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var wallet = scope.ServiceProvider.GetRequiredService<IWalletService>();
                (await wallet.GetBalanceAsync(buyerUserId)).Should().Be(150_000m);

                var debt = await db.SellerDebt.AsNoTracking().SingleAsync(d => d.OrderSellerGroupId == groupId);
                debt.IsSettled.Should().BeTrue();

                var txIds = await db.LedgerTransaction.AsNoTracking()
                    .Where(t => t.OrderId == order.OrderId || t.SellerDebtId == debt.SellerDebtId)
                    .Select(t => t.LedgerTransactionId)
                    .ToListAsync();
                var lines = await db.LedgerLine.AsNoTracking()
                    .Where(l => txIds.Contains(l.LedgerTransactionId))
                    .ToListAsync();

                lines.Sum(l => l.Debit).Should().Be(lines.Sum(l => l.Credit));
                NetBalance(lines, LedgerAccounts.SellerDebtReceivable, sellerId).Should().Be(0m);
                NetBalance(lines, LedgerAccounts.SellerPayableAvailable, sellerId).Should().Be(0m);
                NetBalance(lines, LedgerAccounts.PlatformCommission).Should().Be(0m);
                NetBalance(lines, LedgerAccounts.CustomerRefundPayable).Should().Be(0m);
            }
        }
        finally
        {
            await RestoreSettingsAsync(adminToken, original);
        }
    }

    private static decimal NetBalance(IEnumerable<LedgerLine> lines, string account, int? sellerId = null)
        => lines.Where(l => l.Account == account && (!sellerId.HasValue || l.SellerId == sellerId.Value))
            .Sum(l => l.Debit - l.Credit);

    private async Task CreditWalletAsync(int userId, decimal amount, string dedupKey)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var wallet = scope.ServiceProvider.GetRequiredService<IWalletService>();
        await wallet.AdjustByAdminAsync(userId, new AdjustWalletRequest
        {
            AmountRial = amount,
            Note = "B117 credit",
            DeduplicationKey = dedupKey
        });
    }

    private async Task<(int SellerId, int Listing1Id, int Listing2Id)> SeedTwoItemSellerListingsAsync(
        int sellerUserId, string suffix, decimal price1, decimal price2, decimal commissionRate)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var seller = new Seller
        {
            UserId = sellerUserId,
            StoreName = $"Seller-{suffix}",
            Slug = $"seller-{suffix}",
            Status = SellerStatus.Approved,
            IsActive = true,
            CommissionRate = commissionRate
        };
        db.Seller.Add(seller);

        var p = new Product { Name = $"Prod-{suffix}", SubcategoryId = 1, Unit = UnitOfMeasurement.Piece };
        db.Product.Add(p);
        await db.SaveChangesAsync();

        var v1 = new ProductVariant { ProductId = p.ProductId, Name = "A", Sku = $"VA-{suffix}" };
        var v2 = new ProductVariant { ProductId = p.ProductId, Name = "B", Sku = $"VB-{suffix}" };
        db.ProductVariant.AddRange(v1, v2);
        await db.SaveChangesAsync();

        var l1 = new SellerProduct { SellerId = seller.SellerId, VariantId = v1.VariantId, Price = price1, Status = SellerProductStatus.Active };
        var l2 = new SellerProduct { SellerId = seller.SellerId, VariantId = v2.VariantId, Price = price2, Status = SellerProductStatus.Active };
        db.SellerProduct.AddRange(l1, l2);
        await db.SaveChangesAsync();

        var wh = await db.Warehouse.FirstAsync(w => w.SellerId == null);
        db.Inventory.AddRange(new Inventory(l1.ListingId, wh.WarehouseId, 20m), new Inventory(l2.ListingId, wh.WarehouseId, 20m));
        await db.SaveChangesAsync();

        return (seller.SellerId, l1.ListingId, l2.ListingId);
    }

    private async Task<(string Token, int UserId)> RegisterCustomerWithIdAsync()
    {
        var token = await RegisterAndGetTokenAsync();
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userId = await db.User.OrderByDescending(u => u.UserId).Select(u => u.UserId).FirstAsync();
        return (token, userId);
    }

    private async Task EnsurePlatformWarehouseAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await db.Warehouse.AnyAsync(w => w.SellerId == null))
            return;

        var province = new Province { ProvinceName = "تهران-B117" };
        db.Province.Add(province);
        await db.SaveChangesAsync();

        var city = new City { CityName = "تهران", ProvinceId = province.ProvinceId };
        db.City.Add(city);
        await db.SaveChangesAsync();

        var userId = await db.User.Select(u => u.UserId).FirstAsync();
        var addr = new Address
        {
            UserId = userId,
            CityId = city.CityId,
            StreetAddress = "انبار مرکزی",
            Plaque = "1",
            Unit = "1",
            PostalCode = "1111111111",
            RecipientFirstName = "انبار",
            RecipientLastName = "مرکزی"
        };
        db.Address.Add(addr);
        await db.SaveChangesAsync();

        db.Warehouse.Add(new Warehouse { Name = "انبار مرکزی B117", AddressId = addr.AddressId, SellerId = null });
        await db.SaveChangesAsync();
    }

    private async Task<PublicStoreSettingsDto> SetStoreSettingsAsync(string adminToken, StoreMode mode, bool enableCod, bool enableBankTransfer)
    {
        Client.DefaultRequestHeaders.Authorization = null;
        var current = (await Client.GetFromJsonAsync<PublicStoreSettingsDto>("/api/v1/store/settings", TestJson.Options))!;

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var resp = await Client.PutAsJsonAsync("/api/v1/admin/store/settings", new UpdateStoreSettingsDto
        {
            StoreMode = mode,
            StoreName = current.StoreName,
            CurrencyLabel = current.CurrencyLabel,
            EnableCod = enableCod,
            EnableBankTransfer = enableBankTransfer,
            FreeShippingThresholdRial = current.FreeShippingThresholdRial
        }, TestJson.Options);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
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
            FreeShippingThresholdRial = original.FreeShippingThresholdRial
        }, TestJson.Options);
    }
}