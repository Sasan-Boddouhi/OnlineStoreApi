using Application.Entities;
using BusinessLogic.DTOs.Auth;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Contact;
using BusinessLogic.DTOs.Invoice;
using BusinessLogic.DTOs.Media;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.DTOs.ProductSubcategory;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.DTOs.Store;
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

/// <summary>Phase 17 (Batch 108) — تست‌های یکپارچهٔ آپلود مدیا، ورود مستقیم با OTP، فرم تماس با ما و پرداخت در محل/کارت‌به‌کارت.</summary>
public class Phase17Batch108MediaOtpLoginContactAndCodTests : ControllerIntegrationTestBase
{
    private static readonly byte[] MinimalPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    public Phase17Batch108MediaOtpLoginContactAndCodTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task ContactMessages_PublicSubmit_And_AdminTriage()
    {
        var adminToken = await GetAdminTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        // Anonymous submission succeeds with 201
        Client.DefaultRequestHeaders.Authorization = null;
        var createResp = await Client.PostAsJsonAsync("/api/v1/storefront/contact", new CreateContactMessageDto
        {
            FullName = $"سارا تست {suffix}",
            PhoneNumber = "+98 912 345 6789",
            Email = "sara@example.com",
            Subject = "سوال درباره ارسال",
            Message = "آیا به شیراز ارسال دارید؟"
        }, TestJson.Options);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await createResp.Content.ReadFromJsonAsync<ContactMessageDto>(TestJson.Options))!;
        created.PhoneNumber.Should().Be("09123456789");
        created.Status.Should().Be(ContactMessageStatus.New);

        // Anonymous cannot read admin inbox
        (await Client.GetAsync("/api/v1/admin/contact-messages")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Admin lists and marks Replied
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var list = await Client.GetFromJsonAsync<PagedResult<ContactMessageDto>>(
            "/api/v1/admin/contact-messages?status=New&pageSize=50", TestJson.Options);
        list!.Items.Should().Contain(m => m.ContactMessageId == created.ContactMessageId);

        var patchResp = await Client.PatchAsJsonAsync($"/api/v1/admin/contact-messages/{created.ContactMessageId}",
            new UpdateContactMessageDto { Status = ContactMessageStatus.Replied, AdminNote = "تماس گرفته شد" }, TestJson.Options);
        patchResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = (await patchResp.Content.ReadFromJsonAsync<ContactMessageDto>(TestJson.Options))!;
        updated.Status.Should().Be(ContactMessageStatus.Replied);
        updated.AdminNote.Should().Be("تماس گرفته شد");
        updated.HandledAtUtc.Should().NotBeNull();
    }

    [Fact]
    public async Task AdminMedia_UploadAndDelete_WorksForAdmin_AndRejectsCustomer()
    {
        var adminToken = await GetAdminTokenAsync();
        var customerToken = await RegisterAndGetTokenAsync();

        using var customerForm = new MultipartFormDataContent();
        var cBytes = new ByteArrayContent(MinimalPng);
        cBytes.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        customerForm.Add(cBytes, "file", "banner.png");

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        (await Client.PostAsync("/api/v1/admin/media/upload", customerForm)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var adminForm = new MultipartFormDataContent();
        var aBytes = new ByteArrayContent(MinimalPng);
        aBytes.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        adminForm.Add(aBytes, "file", "banner.png");

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var uploadResp = await Client.PostAsync("/api/v1/admin/media/upload", adminForm);
        uploadResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var uploaded = (await uploadResp.Content.ReadFromJsonAsync<UploadedMediaDto>(TestJson.Options))!;
        uploaded.Url.Should().NotBeNullOrWhiteSpace();
        uploaded.SizeBytes.Should().Be(MinimalPng.Length);

        var delResp = await Client.DeleteAsync($"/api/v1/admin/media?url={Uri.EscapeDataString(uploaded.Url)}");
        delResp.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task PasswordlessOtpLogin_IssuesTokens_AndIsSingleUse()
    {
        // Register a fresh customer and grab their phone number
        await RegisterAndGetTokenAsync();
        string phone;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            phone = await db.User.OrderByDescending(u => u.UserId).Select(u => u.PhoneNumber).FirstAsync();
        }

        // Request Login OTP
        Client.DefaultRequestHeaders.Authorization = null;
        var sendResp = await Client.PostAsJsonAsync("/api/v1/auth/otp/send", new OtpSendDto
        {
            PhoneNumber = phone,
            Purpose = OtpPurpose.Login
        }, TestJson.Options);
        sendResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var code = Factory.Sms.LastCodeFor(phone);
        code.Should().NotBeNullOrWhiteSpace();

        // Login with OTP
        var loginResp = await Client.PostAsJsonAsync("/api/v1/auth/otp/login", new OtpLoginDto
        {
            PhoneNumber = phone,
            Code = code,
            DeviceId = "otp-login-device"
        }, TestJson.Options);
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = (await loginResp.Content.ReadFromJsonAsync<AuthResultDto>(TestJson.Options))!;
        auth.AccessToken.Should().NotBeNullOrWhiteSpace();

        // Verify token works on /auth/me
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        (await Client.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);

        // OTP cannot be reused
        Client.DefaultRequestHeaders.Authorization = null;
        var reuseResp = await Client.PostAsJsonAsync("/api/v1/auth/otp/login", new OtpLoginDto
        {
            PhoneNumber = phone,
            Code = code
        }, TestJson.Options);
        reuseResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task CodAndBankTransfer_RespectStoreSettings_AndCompleteFullLifecycle()
    {
        var adminToken = await GetAdminTokenAsync();
        var customerToken = await RegisterAndGetTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();
        var listingId = await CreateStoreProductAsync(adminToken, $"دریل شارژی {suffix}", 350_000m, stock: 10m);

        // 1) Disabled by default
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 1 }, TestJson.Options);

        var codDisabled = await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
        {
            ShippingFullName = "مشتری COD",
            ShippingAddress = "تهران",
            ShippingPhoneNumber = "09120001081",
            PaymentMethod = OrderPaymentMethod.CashOnDelivery
        }, TestJson.Options);
        codDisabled.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await codDisabled.Content.ReadAsStringAsync()).Should().Contain("COD_DISABLED");

        var btDisabled = await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
        {
            ShippingFullName = "مشتری کارت به کارت",
            ShippingAddress = "تهران",
            ShippingPhoneNumber = "09120001081",
            PaymentMethod = OrderPaymentMethod.BankTransfer
        }, TestJson.Options);
        btDisabled.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await btDisabled.Content.ReadAsStringAsync()).Should().Contain("BANK_TRANSFER_DISABLED");

        // 2) Enable COD & BankTransfer in StoreSettings
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var currentSettings = await Client.GetFromJsonAsync<PublicStoreSettingsDto>("/api/v1/store/settings", TestJson.Options);
        (await Client.PutAsJsonAsync("/api/v1/admin/store/settings", new UpdateStoreSettingsDto
        {
            StoreMode = currentSettings!.StoreMode,
            StoreName = currentSettings.StoreName,
            CurrencyLabel = currentSettings.CurrencyLabel,
            EnableCod = true,
            EnableBankTransfer = true,
            BankTransferInstructions = "6037-9979-0000-0000"
        }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

        try
        {
            // 3) COD checkout -> Processing immediately, PaidAtUtc = null, cannot initiate online gateway
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
            var codOrder = await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
            {
                ShippingFullName = "مشتری COD",
                ShippingAddress = "تهران",
                ShippingPhoneNumber = "09120001082",
                PaymentMethod = OrderPaymentMethod.CashOnDelivery
            }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);

            codOrder!.PaymentMethod.Should().Be(OrderPaymentMethod.CashOnDelivery);
            codOrder.Status.Should().Be(OrderStatus.Processing);
            codOrder.PaidAtUtc.Should().BeNull();

            // 4) BankTransfer checkout -> Pending -> customer submits receipt -> admin confirms -> Processing + Paid + Ledger + Outbox
            await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 1 }, TestJson.Options);
            var btOrder = await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
            {
                ShippingFullName = "مشتری کارت به کارت",
                ShippingAddress = "اصفهان",
                ShippingPhoneNumber = "09120001083",
                PaymentMethod = OrderPaymentMethod.BankTransfer
            }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);

            btOrder!.PaymentMethod.Should().Be(OrderPaymentMethod.BankTransfer);
            btOrder.Status.Should().Be(OrderStatus.Pending);

            var submitResp = await Client.PostAsJsonAsync($"/api/v1/orders/{btOrder.OrderId}/bank-transfer/receipt",
                new SubmitBankTransferReceiptDto { Reference = $"TRX-{suffix}" }, TestJson.Options);
            submitResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var withReceipt = (await submitResp.Content.ReadFromJsonAsync<OrderDto>(TestJson.Options))!;
            withReceipt.BankTransferReceiptReference.Should().Be($"TRX-{suffix}");

            // Customer cannot confirm own bank transfer
            (await Client.PostAsJsonAsync($"/api/v1/orders/{btOrder.OrderId}/bank-transfer/confirm",
                new ConfirmBankTransferDto(), TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

            // Admin confirms
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var confirmResp = await Client.PostAsJsonAsync($"/api/v1/orders/{btOrder.OrderId}/bank-transfer/confirm",
                new ConfirmBankTransferDto { Note = "واریز در حساب رویت شد" }, TestJson.Options);
            confirmResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var confirmed = (await confirmResp.Content.ReadFromJsonAsync<OrderDto>(TestJson.Options))!;
            confirmed.Status.Should().Be(OrderStatus.Processing);
            confirmed.PaidAtUtc.Should().NotBeNull();

            var receipt = await Client.GetFromJsonAsync<OrderReceiptDto>($"/api/v1/orders/{btOrder.OrderId}/receipt", TestJson.Options);
            receipt!.Status.Should().Be(InvoiceStatus.Paid);

            using var scope = Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var ledgerTx = await db.LedgerTransaction.Include(t => t.Lines)
                .FirstOrDefaultAsync(t => t.OrderId == btOrder.OrderId && t.Kind == LedgerKinds.BankTransferConfirmed);
            ledgerTx.Should().NotBeNull();
            ledgerTx!.Lines.Sum(l => l.Debit).Should().Be(ledgerTx.Lines.Sum(l => l.Credit));
            ledgerTx.Lines.Should().Contain(l => l.Account == LedgerAccounts.Bank && l.Debit == 350_000m);
        }
        finally
        {
            // Restore default settings so shared factory tests stay clean
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            await Client.PutAsJsonAsync("/api/v1/admin/store/settings", new UpdateStoreSettingsDto
            {
                StoreMode = currentSettings.StoreMode,
                StoreName = currentSettings.StoreName,
                CurrencyLabel = currentSettings.CurrencyLabel,
                EnableCod = false,
                EnableBankTransfer = false
            }, TestJson.Options);
        }
    }

    private async Task<int> CreateStoreProductAsync(string adminToken, string name, decimal price, decimal stock)
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var cat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"Cat-B108-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        var sub = await (await Client.PostAsJsonAsync("/api/v1/subcategories",
            new CreateProductSubcategoryDto { SubcategoryName = $"Sub-B108-{suffix}", CategoryId = cat!.ProductCategoryId }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductSubcategoryDto>(TestJson.Options);

        var prod = await (await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = name,
            Unit = UnitOfMeasurement.Piece,
            SubcategoryId = sub!.SubcategoryId,
            CategoryId = cat.ProductCategoryId
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        var variantId = prod!.Variants.First().VariantId;
        var offer = await (await Client.PutAsJsonAsync(
            $"/api/v1/products/{prod.ProductId}/variants/{variantId}/offer",
            new UpsertStoreOfferDto { Price = price, AddedQuantity = stock }, TestJson.Options))
            .Content.ReadFromJsonAsync<StoreOfferDto>(TestJson.Options);

        return offer!.ListingId;
    }

    private async Task EnsurePlatformWarehouseAsync()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await db.Warehouse.AnyAsync(w => w.SellerId == null))
            return;

        var province = new Province { ProvinceName = "تهران-B108" };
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

        db.Warehouse.Add(new Warehouse
        {
            Name = "انبار مرکزی B108",
            AddressId = addr.AddressId,
            SellerId = null
        });
        await db.SaveChangesAsync();
    }
}