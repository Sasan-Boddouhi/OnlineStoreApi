using Application.Entities;
using BusinessLogic.DTOs.Address;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Media;
using BusinessLogic.DTOs.Merchandising;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.DTOs.ProductSubcategory;
using BusinessLogic.DTOs.Province;
using BusinessLogic.DTOs.Seller;
using BusinessLogic.DTOs.Shipping;
using BusinessLogic.DTOs.Store;
using BusinessLogic.DTOs.Storefront;
using BusinessLogic.DTOs.Wallet;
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
/// Phase 17 (Batch 113) — تست‌های رگرسیون یکپارچگی ارجاعی، محافظت تمام مسیرهای حذف
/// و جلوگیری از خطای ۵۰۰ یا پاک‌شدن بی‌صدای دیتا/فایل.
/// </summary>
public class Phase17Batch113ReferentialIntegrityTests : ControllerIntegrationTestBase
{
    private static readonly byte[] MinimalPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    public Phase17Batch113ReferentialIntegrityTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task AdminMediaDelete_RejectsReferencedBannerFileWith409_And_RejectsExternalUrlWith400()
    {
        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        // External / traversal URL -> 400
        (await Client.DeleteAsync("/api/v1/admin/media?url=https://evil.example/a.png"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.DeleteAsync("/api/v1/admin/media?url=/uploads/../secret.png"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Upload valid image and attach to StoreBanner
        using var form = BuildPngForm();
        var upResp = await Client.PostAsync("/api/v1/admin/media/upload", form);
        upResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var uploaded = (await upResp.Content.ReadFromJsonAsync<UploadedMediaDto>(TestJson.Options))!;

        var bannerResp = await Client.PostAsJsonAsync("/api/v1/admin/storefront/banners", new UpsertStoreBannerDto
        {
            Title = "بنر B113",
            Placement = BannerPlacement.HeroSlider,
            ImageUrl = uploaded.Url,
            IsActive = true
        }, TestJson.Options);
        bannerResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // Deleting referenced file -> 409 RESOURCE_IN_USE
        var delResp = await Client.DeleteAsync($"/api/v1/admin/media?url={Uri.EscapeDataString(uploaded.Url)}");
        delResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await delResp.Content.ReadAsStringAsync()).Should().Contain("RESOURCE_IN_USE");
    }

    [Fact]
    public async Task UserDelete_BlocksWalletBalanceAndActiveOrders_And_DeactivatesSellerStore()
    {
        var adminToken = await GetAdminTokenAsync();
        var (customerToken, customerUserId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();
        var listingId = await CreateStoreProductAsync(adminToken, $"آچار فرانسه {suffix}", 200_000m, stock: 5m);

        // 1) Positive wallet balance -> 409 USER_HAS_WALLET_BALANCE
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await Client.PostAsJsonAsync($"/api/v1/admin/wallets/{customerUserId}/adjust",
            new AdjustWalletRequest { AmountRial = 100_000m, Note = "B113" }, TestJson.Options))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var delWalletResp = await Client.DeleteAsync($"/api/v1/users/{customerUserId}");
        delWalletResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await delWalletResp.Content.ReadAsStringAsync()).Should().Contain("USER_HAS_WALLET_BALANCE");

        // Drain wallet via checkout (now user has active Pending order, 0 wallet) -> 409 USER_HAS_ACTIVE_ORDERS
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 1 }, TestJson.Options);
        var orderResp = await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
        {
            ShippingFullName = "مشتری B113",
            ShippingAddress = "تهران",
            ShippingPhoneNumber = "09120001131",
            UseWalletBalance = true
        }, TestJson.Options);
        orderResp.StatusCode.Should().Be(HttpStatusCode.OK);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var delOrderResp = await Client.DeleteAsync($"/api/v1/users/{customerUserId}");
        delOrderResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await delOrderResp.Content.ReadAsStringAsync()).Should().Contain("USER_HAS_ACTIVE_ORDERS");

        // 2) Deleting a seller user with 0 open settlements/orders/wallet deactivates their Seller & Listings
        var (_, sellerUserId) = await RegisterCustomerWithIdAsync();
        int sellerId, sellerListingId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var seller = new Seller
            {
                UserId = sellerUserId,
                StoreName = $"DelSeller-{suffix}",
                Status = SellerStatus.Approved,
                IsActive = true
            };
            db.Seller.Add(seller);
            await db.SaveChangesAsync();
            sellerId = seller.SellerId;

            var variantId = await db.ProductVariant.Select(v => v.VariantId).FirstAsync();
            var sp = new SellerProduct
            {
                SellerId = sellerId,
                VariantId = variantId,
                Price = 150_000m,
                Status = SellerProductStatus.Active
            };
            db.SellerProduct.Add(sp);
            await db.SaveChangesAsync();
            sellerListingId = sp.ListingId;
        }

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await Client.DeleteAsync($"/api/v1/users/{sellerUserId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Seller.AsNoTracking().FirstAsync(s => s.SellerId == sellerId)).IsActive.Should().BeFalse();
            (await db.SellerProduct.AsNoTracking().FirstAsync(l => l.ListingId == sellerListingId))
                .Status.Should().Be(SellerProductStatus.Inactive);
        }
    }

    [Fact]
    public async Task SellerDelete_BlocksDefaultSellerAndKycBankAccountWith409_Not500()
    {
        var adminToken = await GetAdminTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        // Trigger default seller creation via product offer
        await CreateStoreProductAsync(adminToken, $"چسب برق {suffix}", 50_000m, stock: 2m);

        int defaultSellerId, kycSellerId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            defaultSellerId = await db.Seller.Where(s => s.IsStoreDefault).Select(s => s.SellerId).FirstAsync();

            var (_, kycUserId) = await RegisterCustomerWithIdAsync();
            var kycSeller = new Seller
            {
                UserId = kycUserId,
                StoreName = $"KycSeller-{suffix}",
                Status = SellerStatus.Pending,
                IsActive = true
            };
            db.Seller.Add(kycSeller);
            await db.SaveChangesAsync();
            kycSellerId = kycSeller.SellerId;

            db.SellerBankAccount.Add(new SellerBankAccount
            {
                SellerId = kycSellerId,
                Sheba = "IR820540102680020817909002",
                HolderName = "تست"
            });
            await db.SaveChangesAsync();
        }

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await Client.DeleteAsync($"/api/v1/sellers/{defaultSellerId}")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var kycDel = await Client.DeleteAsync($"/api/v1/sellers/{kycSellerId}");
        kycDel.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await kycDel.Content.ReadAsStringAsync()).Should().Contain("SELLER_HAS_DEPENDENCIES");
    }

    [Fact]
    public async Task ListingDelete_WithCartItemOrPositiveStock_SoftDeactivatesInsteadOf500OrCascadeWipe()
    {
        var adminToken = await GetAdminTokenAsync();
        var (sellerToken, sellerUserId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        int listingId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var seller = new Seller
            {
                UserId = sellerUserId,
                StoreName = $"CartListingSeller-{suffix}",
                Status = SellerStatus.Approved,
                IsActive = true
            };
            db.Seller.Add(seller);
            await db.SaveChangesAsync();

            var cat = await db.ProductCategory.FirstAsync();
            var sub = await db.ProductSubcategory.FirstAsync(s => s.CategoryId == cat.CategoryId);
            var prod = new Product { Name = $"ProdList-{suffix}", Slug = $"prod-list-{suffix}", CategoryId = cat.CategoryId, SubcategoryId = sub.SubcategoryId };
            db.Product.Add(prod);
            await db.SaveChangesAsync();

            var variant = new ProductVariant { ProductId = prod.ProductId, Name = "V1", Sku = $"SKU-L-{suffix}", IsActive = true };
            db.ProductVariant.Add(variant);
            await db.SaveChangesAsync();

            var listing = new SellerProduct { SellerId = seller.SellerId, VariantId = variant.VariantId, Price = 120_000m, Status = SellerProductStatus.Active };
            db.SellerProduct.Add(listing);
            await db.SaveChangesAsync();
            listingId = listing.ListingId;

            var wh = await db.Warehouse.FirstAsync(w => w.SellerId == null);
            db.Inventory.Add(new Inventory(listingId, wh.WarehouseId, 10m));
            await db.SaveChangesAsync();
        }

        // Buyer adds listing to cart
        var (buyerToken, _) = await RegisterCustomerWithIdAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
        var addCartResp = await Client.PostAsJsonAsync(
            "/api/v1/carts/items",
            new AddCartItemDto { ListingId = listingId, Quantity = 1 },
            TestJson.Options);
        addCartResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Seller deletes listing -> MUST return 204, soft-deactivate, and preserve Inventory!
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", sellerToken);
        (await Client.DeleteAsync($"/api/v1/listings/{listingId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var fresh = await db.SellerProduct.AsNoTracking().FirstAsync(l => l.ListingId == listingId);
            fresh.Status.Should().Be(SellerProductStatus.Inactive);
            var inv = await db.Inventory.AsNoTracking().FirstOrDefaultAsync(i => i.ListingId == listingId);
            inv.Should().NotBeNull();
            inv!.Quantity.Should().Be(10m);
        }

        _ = adminToken;
    }

    [Fact]
    public async Task VariantAndProductDelete_BlocksCrossProductInactiveListingLastVariantAndReactivation()
    {
        var adminToken = await GetAdminTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var prod = await (await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = $"VariantGuard-{suffix}",
            Unit = UnitOfMeasurement.Piece,
            SubcategoryId = 1
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        var defaultVariantId = prod!.Variants.First().VariantId;

        // Deleting last active variant of an active product -> 409 PRODUCT_REQUIRES_VARIANT
        var delLastResp = await Client.DeleteAsync($"/api/v1/products/{prod.ProductId}/variants/{defaultVariantId}");
        delLastResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await delLastResp.Content.ReadAsStringAsync()).Should().Contain("PRODUCT_REQUIRES_VARIANT");

        // Create second variant -> cross-product delete with wrong productId -> 404
        var v2 = await (await Client.PostAsJsonAsync($"/api/v1/products/{prod.ProductId}/variants", new CreateProductVariantDto
        {
            ProductId = prod.ProductId,
            Name = "V2",
            Sku = $"V2-B113-{suffix}"
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductVariantDto>(TestJson.Options);

        (await Client.DeleteAsync($"/api/v1/products/999999/variants/{v2!.VariantId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Attach inactive listing to v2 -> delete must return 409 VARIANT_HAS_LISTINGS (NOT 500!)
        (await Client.PutAsJsonAsync($"/api/v1/products/{prod.ProductId}/variants/{v2.VariantId}/offer", new UpsertStoreOfferDto
        {
            Price = 100_000m,
            Status = SellerProductStatus.Inactive
        }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

        var delWithInactiveListing = await Client.DeleteAsync($"/api/v1/products/{prod.ProductId}/variants/{v2.VariantId}");
        delWithInactiveListing.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await delWithInactiveListing.Content.ReadAsStringAsync()).Should().Contain("VARIANT_HAS_LISTINGS");

        // Soft-delete product -> deactivates variants & blocks UpsertStoreOfferAsync
        (await Client.DeleteAsync($"/api/v1/products/{prod.ProductId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var offerOnDeleted = await Client.PutAsJsonAsync($"/api/v1/products/{prod.ProductId}/variants/{defaultVariantId}/offer", new UpsertStoreOfferDto
        {
            Price = 100_000m,
            Status = SellerProductStatus.Active
        }, TestJson.Options);
        offerOnDeleted.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task ReferenceDeletes_Return409InsteadOf500_ForWarehouseAddressShippingZoneCategoryAndMerchandising()
    {
        var adminToken = await GetAdminTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        // 1) Platform warehouse cannot be deleted (409)
        int platformWarehouseId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            platformWarehouseId = await db.Warehouse.Where(w => w.SellerId == null).Select(w => w.WarehouseId).FirstAsync();
        }
        var delWh = await Client.DeleteAsync($"/api/v1/warehouses/{platformWarehouseId}");
        delWh.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 2) Province with ShippingMethodZone -> 409 (NOT 500!)
        var prov = await (await Client.PostAsJsonAsync("/api/v1/provinces",
            new CreateProvinceDto { ProvinceName = $"ProvZone-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProvinceDto>(TestJson.Options);
        var sm = await (await Client.PostAsJsonAsync("/api/v1/shipping-methods", new CreateShippingMethodDto
        {
            Name = $"SM-{suffix}",
            Slug = $"sm-b113-{suffix}",
            BaseCost = 50_000m
        }, TestJson.Options)).Content.ReadFromJsonAsync<ShippingMethodDto>(TestJson.Options);

        (await Client.PutAsJsonAsync($"/api/v1/shipping-methods/{sm!.ShippingMethodId}/zones/{prov!.ProvinceId}", new UpsertShippingMethodZoneDto
        {
            BaseCost = 60_000m,
            CostPerKg = 5_000m,
            EstimatedDays = 2,
            IsAvailable = true
        }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

        var delProv = await Client.DeleteAsync($"/api/v1/provinces/{prov.ProvinceId}");
        delProv.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await delProv.Content.ReadAsStringAsync()).Should().Contain("PROVINCE_HAS_SHIPPING_ZONES");

        // 3) Category referenced by NavigationMenuItem -> 409 (NOT 500!)
        var cat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"MenuCat-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);
        (await Client.PostAsJsonAsync("/api/v1/admin/storefront/menus", new UpsertNavigationMenuItemDto
        {
            MenuLocation = MenuLocation.Header,
            Label = "لینک دسته",
            CategoryId = cat!.ProductCategoryId,
            IsActive = true
        }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.Created);

        var delCat = await Client.DeleteAsync($"/api/v1/categories/{cat.ProductCategoryId}");
        delCat.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await delCat.Content.ReadAsStringAsync()).Should().Contain("CATEGORY_IN_USE_BY_MENU");

        // 4) Non-empty Collection & assigned Tag -> 409
        var prod = await (await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = $"MerchProd-{suffix}",
            Unit = UnitOfMeasurement.Piece,
            SubcategoryId = 1
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        var col = await (await Client.PostAsJsonAsync("/api/v1/collections", new UpsertProductCollectionDto
        {
            Title = $"Col-{suffix}",
            Slug = $"col-b113-{suffix}"
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductCollectionDto>(TestJson.Options);
        (await Client.PutAsJsonAsync($"/api/v1/collections/{col!.ProductCollectionId}/products",
            new SetCollectionProductsDto { ProductIds = [prod!.ProductId] }, TestJson.Options))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await Client.DeleteAsync($"/api/v1/collections/{col.ProductCollectionId}")).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var tag = await (await Client.PostAsJsonAsync("/api/v1/tags", new CreateProductTagDto
        {
            Name = $"Tag-{suffix}",
            Slug = $"tag-b113-{suffix}"
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductTagDto>(TestJson.Options);
        (await Client.PutAsJsonAsync($"/api/v1/products/{prod.ProductId}/tags",
            new SetProductTagsDto { TagIds = [tag!.ProductTagId] }, TestJson.Options))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await Client.DeleteAsync($"/api/v1/tags/{tag.ProductTagId}")).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 5) Address attached to Warehouse -> 409 ADDRESS_IN_USE_BY_WAREHOUSE (NOT 500!)
        int warehouseAddressId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            warehouseAddressId = await db.Warehouse.Where(w => w.WarehouseId == platformWarehouseId).Select(w => w.AddressId).FirstAsync();
        }
        var delAddr = await Client.DeleteAsync($"/api/v1/users/me/addresses/{warehouseAddressId}");
        delAddr.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await delAddr.Content.ReadAsStringAsync()).Should().Contain("ADDRESS_IN_USE_BY_WAREHOUSE");
    }

    private static MultipartFormDataContent BuildPngForm()
    {
        var form = new MultipartFormDataContent();
        var bytes = new ByteArrayContent(MinimalPng);
        bytes.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(bytes, "file", "banner.png");
        return form;
    }

    private async Task<(string Token, int UserId)> RegisterCustomerWithIdAsync()
    {
        var token = await RegisterAndGetTokenAsync();
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userId = await db.User.OrderByDescending(u => u.UserId).Select(u => u.UserId).FirstAsync();
        return (token, userId);
    }

    private async Task<int> CreateStoreProductAsync(string adminToken, string name, decimal price, decimal stock)
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var cat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"Cat-B113-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        var sub = await (await Client.PostAsJsonAsync("/api/v1/subcategories",
            new CreateProductSubcategoryDto { SubcategoryName = $"Sub-B113-{suffix}", CategoryId = cat!.ProductCategoryId }, TestJson.Options))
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

        var province = new Province { ProvinceName = "تهران-B113" };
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
            Name = "انبار مرکزی B113",
            AddressId = addr.AddressId,
            SellerId = null
        });
        await db.SaveChangesAsync();
    }
}