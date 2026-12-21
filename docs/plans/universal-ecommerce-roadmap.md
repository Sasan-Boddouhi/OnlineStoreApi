# Universal White-Label E-Commerce Platform — Roadmap & Implementation Plan

This document captures the product architecture, completed backend milestones (**Phase 16: Batches 94–99**), and the next-stage frontend blueprint (**Phase 17: Batches 100–106**) so development can continue seamlessly on any machine directly from this repository.

---

## 1. Core Architectural Decisions

| Decision | Choice | Rationale |
|---|---|---|
| **Business & Deployment Model** | **White-Label Self-Hosted (Dedicated Per-Client Docker Stack)** | Each store (personal or client) runs an isolated SQL Server + Redis + API + Uploads stack via `docker-compose.store.yml` and `.env.<client>`, configured dynamically through `StoreSettings` without code forks. |
| **Operating Mode** | **Dual Mode (`SingleVendor` + `Marketplace`)** | Controlled dynamically via `PUT /api/v1/admin/store/settings`. In `SingleVendor` mode, marketplace/KYC/payout routes return `409 MARKETPLACE_DISABLED` and an auto-provisioned default store seller handles direct offers (`PUT /api/v1/products/{productId}/variants/{variantId}/offer`). In `Marketplace` mode, full multi-vendor workflows are active. |
| **Universal Industry Support** | **Nested Category Tree + Inherited Attribute Templates + Dynamic Facets + Niche Presets** | Works out-of-the-box for clothing (color swatches, size, fabric, fit, size guide JSON), industrial/hand tools (wattage, voltage, torque, chuck size, brushless, warranty), electronics, weighted/decimal goods, and any other vertical without schema changes per client. |
| **Execution Order** | **Backend & OpenAPI Freeze First (Phase 16) → Frontend SSR & Panels (Phase 17)** | Frontend TypeScript types and API clients are generated directly from the frozen `openapi/v1.json` contract. |

---

## 2. Completed Work — Phase 16 (Backend, Batches 94–99)

All Phase 16 work is committed and pushed on branch **`phase16-universal-store`** (branched off `audit-fixes` at `3f8d363`).

- [x] **Batch 94 (`5e78020`) — `StoreSettings` & Dual Mode (`SingleVendor` / `Marketplace`)**
  - Entity `StoreSettings` (singleton `Id = 1`: branding, colors, contact, Enamad HTML, social links JSON, SEO metadata, `FreeShippingThresholdRial`, `CurrencyLabel`, `StoreMode`) + `Seller.IsStoreDefault` (`UX_Seller_SingleStoreDefault`).
  - Migration: `20261216092611_Phase16_Batch94_StoreSettingsAndMode`.
  - Endpoints: `GET /api/v1/store/settings`, `PUT /api/v1/admin/store/settings`, `AppConfigDto.storeMode`, `PUT /api/v1/products/{productId}/variants/{variantId}/offer`.
  - Filter: `MarketplaceOnlyAttribute` (`409 MARKETPLACE_DISABLED`, registered in `ErrorCodes.All` & `openapi/error-codes.json`).
  - Free-shipping threshold wired into `CheckoutService.QuoteAsync` and `CheckoutAsync`.

- [x] **Batch 95 (`bb02aa7`) — Multi-Level Nested Category Tree & SEO Slugs**
  - `ProductCategory` extended with `ParentCategoryId` (self-FK), unique `Slug`, `MaterializedPath` (`/1/5/12/`), `Depth`, `DisplayOrder`, `ImageUrl`, `IconUrl`, `MetaTitle`, `MetaDescription`; nullable `Product.CategoryId` backfilled from `Subcategory.CategoryId`.
  - Migration: `20261216095436_Phase16_Batch95_NestedCategories`.
  - Endpoints: recursive `GET /api/v1/categories/tree` (keeps `subcategories[]` backwards-compatible), `GET /api/v1/categories/by-slug/{slug}` (with `breadcrumbs[]`), cycle-prevention & cascade reparenting, descendant subtree filtering on `GET /api/v1/products?categoryId=`, and `ProductDto.CategoryPath`.

- [x] **Batch 96 (`073c314`) — Category Attribute Templates, Product Specs & Niche Presets**
  - Entities: `AttributeDefinition`, `AttributeOption`, `CategoryAttribute` (with `InheritToChildren`), `ProductSpecValue`, and optional links on `ProductAttributeValue`.
  - Migration: `20261216103117_Phase16_Batch96_AttributeTemplatesAndSpecs`.
  - Endpoints: `/api/v1/attributes` CRUD + options, `/api/v1/categories/{categoryId}/attributes` (with tree inheritance), `/api/v1/products/{productId}/specs` (`GET`/`PUT`), and idempotent presets `POST /api/v1/admin/catalog/apply-preset/{clothing|tools}`.

- [x] **Batch 97 (`47379dd`) — Faceted Search, Persian Normalization, Rich Content, Variant Images & Compare-At Pricing**
  - `PersianTextNormalizer` (`ي`→`ی`, `ك`→`ک`, Persian/Arabic digits→ASCII, ZWNJ/diacritics).
  - Rich fields on `Product` (`ShortDescription`, `FullDescription`, `MetaTitle`, `MetaDescription`, `SizeGuideOrSpecJson`, `NormalizedSearchText`), dimensions/weight on `ProductVariant` (`WeightGrams`, `LengthCm`, `WidthCm`, `HeightCm`), optional `ProductImage.VariantId`, and `SellerProduct.CompareAtPrice`/`SaleStartsAtUtc`/`SaleEndsAtUtc`.
  - Migration: `20261216105012_Phase16_Batch97_RichCatalogVariantImagesAndPricing`.
  - Endpoints: `GET /api/v1/products/facets` + extended `GET /api/v1/products` (`minPrice`, `maxPrice`, `hasDiscount`, `attrs=code:v1,v2;...`, sorts `price_asc|price_desc|discount`).

- [x] **Batch 98 (`38b6412`) — Lightweight Storefront CMS, Wishlist & Back-in-Stock Alerts**
  - Entities: `StoreBanner` (scheduled placements), `StaticPage`, `NavigationMenuItem` (nested tree), `WishlistItem`, `StockAlertSubscription`.
  - Migration: `20261216111950_Phase16_Batch98_StorefrontCmsAndEngagement`.
  - Endpoints: public `/api/v1/storefront/banners|pages|pages/{slug}|menus` + Admin CRUD; `/api/v1/wishlist` CRUD; `/api/v1/products/variants/{variantId}/stock-alert` + `/api/v1/stock-alerts/my` wired into `InventoryService.AddStockAsync` to enqueue `OutboxEventTypes.StockAvailable` SMS messages in-transaction when stock returns from `0` to `> 0`.

- [x] **Batch 99 (`226cd2a`) — Contract Freeze & White-Label Turnkey Kit**
  - Frozen `openapi/v1.json` (verified via `scripts/generate-openapi.ps1 -Check`), `openapi/error-codes.json`, `docs/api-contract.md`, `docs/white-label-setup.md`, `docker-compose.store.yml`, `.env.store.example`, and `scripts/bootstrap-store.ps1`.

### Verified Baseline (End of Phase 16)
- **Unit Tests:** `793/793` passing
- **Integration Tests (SQLite host):** `961/961` passing

---

## 3. Completed Work — Phase 17 (Complete All-in-One Backend Expansion, Batches 100–106)

All Phase 17 backend batches are committed on branch **`phase16-universal-store`**:

- [x] **Batch 100 (`1326f36`) — Admin Analytics & Operations Dashboard**
  - `GET /api/v1/admin/analytics/overview`, `sales-series`, `top-products`, `low-stock` (`AdminOnly`).

- [x] **Batch 101 (`aadebbb`) — Merchandising (Collections, Tags, Related Products) & 5 Industry Presets**
  - Entities: `ProductCollection`, `ProductCollectionItem`, `ProductTag`, `ProductTagLink`, `ProductRelation`.
  - Migration: `20261220074359_Phase17_Batch101_MerchandisingCollectionsTagsRelations`.
  - Endpoints: `/api/v1/collections`, `/api/v1/collections/{slug}`, `/api/v1/admin/collections`, `/api/v1/tags`, `/api/v1/products/{productId}/tags`, `/api/v1/products/{productId}/related` (with same-category fallback), `GET /api/v1/products?tag=`, plus 3 new presets (`electronics`, `cosmetics`, `home`) alongside `clothing` and `tools`.

- [x] **Batch 102 (`99fe106`) — Product Q&A & Fast Search Autocomplete**
  - Entities: `ProductQuestion`, `ProductAnswer`.
  - Migration: `20261220080738_Phase17_Batch102_ProductQuestionsAndAnswers`.
  - Endpoints: `/api/v1/products/{productId}/questions`, `/api/v1/questions/{questionId}/answers`, `/api/v1/answers/{answerId}/helpful`, `/api/v1/admin/questions` + moderation, and `GET /api/v1/search/suggest` (Persian-normalized categories, brands, and products).

- [x] **Batch 103 (`f71a972`) — Targeted Coupons, Province/Weight Shipping Zones & Wholesale Price Tiers**
  - Extended `Coupon` (`CategoryId` with descendant subtree, `BrandId`, `ProductId`, `FirstOrderOnly`), added `ShippingMethodZone` and `SellerProductPriceTier`.
  - Migration: `20261220083519_Phase17_Batch103_TargetedCouponsShippingZonesAndPriceTiers`.
  - Endpoints: `GET/PUT/DELETE /api/v1/shipping-methods/{id}/zones/{provinceId}`, `GET/PUT /api/v1/listings/{id}/price-tiers`, weight surcharge + province overrides + wholesale tier resolution across Cart, Quote, and Checkout.

- [x] **Batch 104 (`9b69f58`) — Bulk Catalog Ops, UTF-8 BOM CSV Exports, Outbox Monitor/Retry & SEO Sitemap**
  - Endpoints: `POST /api/v1/admin/catalog/bulk-price` (with `DryRun` and rounding step), `POST /api/v1/admin/catalog/bulk-stock`, `GET /api/v1/admin/exports/orders|products` (UTF-8 BOM + CSV formula injection guard), `GET /api/v1/admin/outbox` (masked phones), `POST /api/v1/admin/outbox/{id}/retry`, and `GET /api/v1/storefront/sitemap`.

- [x] **Batch 105 (`07154d5`) — Customer Wallet / Store Credit & Order Status Timeline**
  - Entities: `Wallet` (`RowVersion` guarded), `WalletTransaction` (append-only, idempotent `DeduplicationKey`), `OrderStatusHistory`, and `Order.WalletAmountUsed`/`WalletRefunded`.
  - Migration: `20261220092559_Phase17_Batch105_WalletAndOrderTimeline`.
  - Endpoints: `GET /api/v1/wallet/me`, `GET /api/v1/admin/wallets/{userId}`, `POST /api/v1/admin/wallets/{userId}/adjust`, `GET /api/v1/orders/{id}/timeline` (cross-tenant 404). Partial & full wallet checkout + automatic wallet refund on order cancel/return.

- [x] **Batch 106 (`565da30`) — Contract Freeze & Documentation**
  - Frozen `openapi/v1.json` (verified with `scripts/generate-openapi.ps1 -Check`), updated `docs/api-contract.md`, `docs/plans/universal-ecommerce-roadmap.md`, and `README.md`.

- [x] **Batch 107 (`3949b28`) — Wallet Accounting, Receipt, Outbox & Analytics Fixes**
  - Full-wallet checkout now issues a `Paid` receipt (`Invoice`), enqueues `Order.Paid` SMS outbox, and posts balanced double-entry ledger records (`CustomerWallet` account; combined wallet+gateway payments leave zero `Unallocated`); `OrderDetailsDto` exposes `WalletAmountUsed`, `GatewayPayableAmount`, and `IsPaid`; `AbandonedOrder` guards wallet-paid orders; `AdminAnalytics` adds `PendingProductQuestions` and wallet refunds.

- [x] **Batch 108 (`e268d5c`) — Admin Media Upload, Passwordless OTP Login, Contact Form & COD/Bank-Transfer**
  - Entity `ContactMessage`, `OtpPurpose.Login`, `StoreSettings` (`EnableCod`, `EnableBankTransfer`, `BankTransferInstructions`), `Order.PaymentMethod` + bank-transfer receipt fields, and `LedgerKinds.BankTransferConfirmed`.
  - Migration: `20261220110749_Phase17_Batch108_ContactAndAlternativePayments`.
  - Endpoints: `POST/DELETE /api/v1/admin/media`, `POST /api/v1/auth/otp/login`, `POST /api/v1/storefront/contact`, `GET/PATCH /api/v1/admin/contact-messages`, `POST /api/v1/orders/{id}/bank-transfer/receipt|confirm`.

- [x] **Batch 109 (`156afad`) — Error-Code Registry Freeze & Final Backend Sign-Off**
  - Registered coupon, shipping-zone, price-tier, bulk-ops, outbox, wallet, COD, and bank-transfer error codes in `ErrorCodes.All`, regenerated `openapi/error-codes.json` and `openapi/v1.json`, and updated docs.

- [x] **Batch 110 (`a73ba8f`) — Audit Hardening (BankTransfer/COD Reversals, Wallet Partial Returns, Receipt Upload, Rate Limits & Atomic Bulk Stock)**
  - Added `BankTransferRefunded`, `CodCollected`, and `CodRefunded` double-entry ledger entries; collected `COD` on full delivery (receipt `Paid` + `paidAtUtc` + outbox SMS); excluded unpaid `COD` orders from `AdminAnalytics`; auto-refunded wallet on approved returns for fully wallet-paid orders; added `POST /api/v1/orders/{id}/bank-transfer/receipt/upload` + strict `https`/local URL validation; added `PublicSubmission` and `CartMutation` rate limiters; made `BulkUpdateStockAsync` transactional with ownership checks; tightened `LocalStorageService.ValidateImageSignature` to check `bytesRead`.

- [x] **Batch 111 (`9c4410a`) — Forensic Audit Hardening (Wallet Double-Refund Guard, Multi-Vendor COD Sequencing, Bulk-Price Ownership, Quote/Receipt/CSV Parity & Atomic Cart Merge)**
  - Subtracted prior `OrderCancelRefund`/`ReturnRefund` wallet transactions in `OrderReversalService` and `ReturnRequestService` (plus proportional `PostWalletOrderRefundedAsync`); rejected insufficient balance on explicit `PaymentMethod = Wallet` checkout with `INSUFFICIENT_WALLET_BALANCE`; deferred multi-vendor `COD` payouts and `SellerGroupDelivered` entries until final delivery posts `CodCollected`; enforced `SellerManage` / `IsStoreDefault` ownership in `BulkUpdatePricesAsync`; added optional `PaymentMethod` to `CartQuoteRequest`; exposed `PaymentMethod`, `WalletAmountUsed`, `GatewayPayableAmount` and non-gateway `PaymentReference` on `OrderReceiptDto` (plus `InvoiceProfile`); added `PaymentMethod,WalletAmountUsedRial,PaidAtUtc` columns to orders CSV export; wrapped `MergeAnonymousCartAsync` in a DB transaction; defaulted `.env.store.example` `CURRENCY_LABEL=ریال` with Rial conversion note.

- [x] **Batch 112 (`c86c1af`) — Critical Security, SingleVendor Fulfillment, Production Readiness & Cache Poisoning Fix**
  - Closed platform-wide `orders.read` IDOR by revoking `orders.read` from `Seller` (migration `20261221053241_Phase17_Batch112_RevokeSellerOrdersRead`) and requiring `admin.full` for admin order cancellation; added `POST /api/v1/orders/{id}/ship` (`AdminOnly`) unblocking `SingleVendor` fulfillment; added `KavenegarSmsSender` + `Sms:AllowLoggingInProduction`, fixed `docker-compose.store.yml`/`docker-compose.prod.yml` (`BOOTSTRAP_SUPERADMIN_PHONE`, `ReturnTargets__web`) and `/health/ready` readiness tags; fixed catalog cache poisoning in `QueryContractExtensions` (`int[]`/`string[]`) and minute-truncated `hasDiscount`; moved bank-transfer receipts to private storage served via authenticated `GET /api/v1/orders/{id}/bank-transfer/receipt/file` with old-file cleanup; enforced fail-closed Refresh `DeviceId`, revoked sessions on admin phone change, and hardened `TokenValidationService`, `LoginPhonePartitionMiddleware`, and `JsonDepthGuardMiddleware` (1 MB `413`).

- [x] **Batch 113 (`7fb5541`) — Referential Integrity, Delete Guards & FK 547/787 -> 409 Mapping**
  - Added `RESOURCE_IN_USE` (`409`) to `ErrorCodes.All` / `openapi/error-codes.json` and mapped SQL Server `547` & SQLite `787` FK violations in `DatabaseErrorClassifier` / `ExceptionHandlingMiddleware` (with `Response.HasStarted` guard).
  - Hardened `AdminMediaController` (8 referencing tables + URL/traversal validation + audit) and `ProductImageService` (retain disk file if still referenced by `OrderItem`/other image).
  - Hardened delete/deactivation/tx-leak guards across `UserService` (wallet/orders/payouts/debts, deactivate seller & listings, `EnsureNotSystemAccount` before `!IsActive`, blank email -> `null`), `SellerService` (default seller + 7 tables, soft-deactivate listing on `OrderItem`/`CartItem`/positive `Inventory`, active seller/variant/product checks), `StoreSettingsService`, `EngagementService`, `ProductService.DeleteVariantAsync(productId, variantId)` (product-ownership check, dependency guards before `PRODUCT_REQUIRES_VARIANT`, inactive product variant deactivation), `AddressService`, `AttributeTemplateService`, `ProvinceService`, `ProductCategoryService`, `WarehouseService` (platform warehouse protection), and `MerchandisingService`.
  - Changed `Seller -> SellerProduct`, `Order -> OrderItem`, `Address -> User`, and `CartItem -> ProductVariant` to explicit `DeleteBehavior.Restrict` (migration `20261221070853_Phase17_Batch113_HardenDeleteBehaviors`; Testcontainers migration test written, not run — no Docker).

- [x] **Batch 114 (`79c1a19`) — Financial, Returns, BankTransfer & COD Hardening**
  - Added `ReturnRequest.RowVersion` and `LedgerTransaction.ReturnRequestId` with filtered unique index `IX_LedgerTransaction_Kind_ReturnRequestId` (migration `20261221083058_Phase17_Batch114_ReturnConcurrencyAndLedgerIdempotency`; Testcontainers migration test written, not run — no Docker).
  - Protected submitted `BankTransfer` orders (`BankTransferSubmittedAtUtc != null`) from `AbandonedOrderSweeper` / `OrderReversalService`, blocked online gateway initiation on unpaid `BankTransfer` (`409 ORDER_NOT_PAYABLE`), and fixed `AbandonedPaymentSweeper` catch block crash (removed nested `BeginTransactionAsync`).
  - Wrapped `OrderBankTransferService.ConfirmAsync`, `OrderLifecycleService.MarkDeliveredAsync`, `SellerDashboardService.DeliverSellerGroupAsync`, and `ReturnRequestService.ConfirmRefundAsync` in explicit transactions (with `EnsureInvoiceAsync(..., saveChanges: false)` and `DbUpdateConcurrencyException` -> `409 CONCURRENCY_CONFLICT`).
  - Enforced admin-only (`seller.manage`) COD delivery/collection, blocked returns on unpaid multi-seller COD orders (`409 RETURN_NOT_ALLOWED`), validated `OrderQuantity` on `Piece` returns (`422 QUANTITY_INVALID_FOR_UNIT`), auto-settled full-wallet returns directly to `CustomerWallet` (with `WALLET:...` reference excluded from `returnRefunds` in `AdminAnalytics`), and subtracted prior non-wallet approved returns in `BankTransferRefunded`/`CodRefunded` reversals.
  - Fixed `SellerDashboardService.GetSalesSummaryAsync` (`PaidAtUtc != null`), `AdminAnalyticsService` series/top-products (exclude `Cancelled`/`Returned`), `SellerMeService.GetStatementAsync` (page all payouts & exclude returned groups), `OrderQueryService.IsPaid` (keep `true` on `Credited`), and added `OrderItemDto.ReturnedQuantity` + `LedgerTransactionDto.ReturnRequestId`.

- [x] **Batch 115 — Universal Store Catalog, Search, QA, CMS, Pricing & SEO**
  - Made `Product.SubcategoryId` nullable (migration `20261221091816_Phase17_Batch115_OptionalProductSubcategory` with `Down()` null-data guard; Testcontainers migration test written, not run — no Docker) so all 5 niche presets accept products directly on `ProductCategory` nodes.
  - Extended `GET /api/v1/products?q=` and `GET /api/v1/search/suggest?q=` to match active variant `SKU`/`Barcode` (case-insensitive) and `Brand.Name`.
  - Fixed `minPrice`/`maxPrice` single-listing predicate using `Bind<decimal, decimal>` (preventing cache poisoning), enforced sale date window in `sort=discount`, restricted `ProductAnswerDto.IsOfficial` to staff or owning sellers, added indirect menu cycle detection (`MENU_CYCLE_DETECTED`), split targeted coupons strictly across eligible seller groups (`PricingGroupInput.EligibleSubTotal`), and added `GET /api/v1/brands/by-slug/{slug}`.

### Verified Baseline (End of Phase 17 Batch 117)
- **Build:** `0 Error(s), 0 Warning(s)` (`TreatWarningsAsErrors=true`)
- **Formatting:** `dotnet format "Online Store Application.sln" --verify-no-changes --exclude DataLayer/Migrations --verbosity minimal` passes
- **OpenAPI & Error Codes:** `scripts/generate-openapi.ps1 -Check` and `ErrorCodeCatalogFileTests` pass
- **Unit Tests:** `806/806` passing
- **Integration Tests (SQLite host):** `1,034/1,034` passing (`1,840` automated tests total)
- **SQL Server Migration & Concurrency Tests (`OnlineStore.Tests.Migrations` & `OnlineStore.Tests.Integration.SqlServer`):** Written and compiled for every batch (34 migration + 6 concurrency tests; require Docker/Testcontainers to execute locally or in CI).

---

## 4. Next Stage — Phase 18 (Universal Frontend: SSR Storefront + Admin & Seller Panels)

Recommended stack: **Next.js (App Router) + TypeScript + Tailwind CSS (RTL Persian + Vazirmatn font) + TanStack Query + `openapi-typescript` / `openapi-fetch`** generated directly from the frozen `openapi/v1.json`.

### Planned Batches (Batches 118–124)

- [ ] **Batch 118 — Frontend Workspace, Generated API Client & Dynamic Theme Shell**
  - Initialize `frontend/` (Next.js App Router, strict TypeScript, RTL `dir="rtl"`, Vazirmatn font, Tailwind CSS variables bound to `StoreSettings.primaryColor` / `secondaryColor`).
  - Add script `npm run gen:api` generating typed schemas from `../openapi/v1.json`.
  - Implement BFF/API client wrapper handling JWT access/refresh tokens (`HttpOnly` cookies), `X-Cart-Session` for guest carts, `Idempotency-Key` headers, and standardized `ProblemDetails` Persian error display.
  - Server-side layout loader reading `GET /api/v1/store/settings`, `GET /api/v1/storefront/menus`, and `GET /api/v1/categories/tree` (setting dynamic `<title>`, favicon, logo, footer contact, Enamad, social links, and `storeMode`).

- [ ] **Batch 119 — Storefront Home, Campaigns, Live Search & Static CMS Pages**
  - Home page (`/`): Hero Slider (`HeroSlider`), Category Strip (`CategoryStrip`), Curated Collections (`/api/v1/collections`), On-Sale Products rail (`hasDiscount=true&sort=discount`), Newest Products rail (`sort=newest`), Mid Promo banners (`MidPromo`), Top Rated rail (`sort=rating`).
  - Header mega-menu + instant autocomplete search bar powered by `GET /api/v1/search/suggest`.
  - Dynamic `sitemap.xml` route powered by `GET /api/v1/storefront/sitemap` + Static CMS pages (`/pages/[slug]`).

- [ ] **Batch 120 — Universal Category & Search Listing with Dynamic Faceted Sidebar**
  - Routes: `/categories/[slug]`, `/collections/[slug]`, and `/products` (search, tags & browse).
  - Breadcrumbs from `GET /api/v1/categories/by-slug/{slug}` and dynamic sidebar from `GET /api/v1/products/facets`.
  - URL-synchronized query state (`?q=&tag=&minPrice=&maxPrice=&hasDiscount=&attrs=&sort=&pageNumber=`) + Persian sort bar.

- [ ] **Batch 121 — Product Detail Page (PDP)**
  - Route: `/products/[slug]` (SSR metadata + JSON-LD structured data).
  - Variant-linked image gallery (`ProductImage.variantId`), variant selector, wholesale price tiers table (`/api/v1/listings/{id}/price-tiers`), multi-vendor offer comparison box (auto-hidden in `SingleVendor` mode).
  - Specs table, Size Guide / Spec Sheet modal, verified-buyer reviews, Product Q&A tab (`/api/v1/products/{id}/questions`), Related/Cross-sell/Accessories rail (`/api/v1/products/{id}/related`), Wishlist toggle, and Back-in-Stock alert modal.

- [ ] **Batch 122 — Auth, Cart, Checkout (Wallet + Zones), Payment & Customer Account**
  - OTP registration, login, forgot/reset password, and active sessions (`/account/sessions`).
  - Slide-over cart + `/cart` page with live **Free Shipping progress bar**, wholesale tier badges, and guest-to-user merge.
  - Checkout page (`/checkout`): saved address / province zone shipping calculator, coupon preview, **Use Wallet Balance** toggle (`POST /api/v1/carts/quote` + `POST /api/v1/carts/checkout`), Zarinpal payment & callback verification.
  - Customer Account (`/account`): Orders + **Order Status Timeline** (`GET /api/v1/orders/{id}/timeline`), Printable Receipt (`GET /api/v1/orders/{id}/receipt`), **My Wallet** (`GET /api/v1/wallet/me`), Returns, Addresses, Wishlist, and Stock Alerts.

- [ ] **Batch 123 — Dynamic Admin Panel (`/admin/*`)**
  - Analytics Dashboard (`overview`, `sales-series`, `top-products`, `low-stock`), Store Settings & Branding (`SingleVendor` ↔ `Marketplace` toggle), 5 one-click Niche Presets (`clothing`, `tools`, `electronics`, `cosmetics`, `home`).
  - Catalog Studio (Nested Categories, Attribute Templates, Product Studio, Collections, Tags, Related Products, Bulk Price/Stock editor with DryRun, Wholesale Price Tiers).
  - Operations: Orders, Returns, Targeted Coupons, Province Shipping Zones, Customer Wallets, Reviews & Q&A Moderation, Storefront CMS, Outbox Monitor/Retry, CSV Exports (Orders & Products), Audit Logs, and Payments.

- [ ] **Batch 124 — Marketplace Seller Panel & Full-Stack Docker Compose**
  - Conditional `/seller/*` portal (hidden when `storeMode === 'SingleVendor'`): Seller onboarding & KYC, Listings, Price Tiers & Inventory, Parcel shipping/delivery, Seller self-service (`sellers/me/*`), and Payouts.
  - Multi-stage `frontend/Dockerfile` + adding `frontend` service and reverse-proxy routing into `docker-compose.store.yml`.

---

## 5. Portable Development Guide (Working From Any Machine)

### Clone or Sync Latest Branch
```bash
git fetch origin
git checkout phase16-universal-store
git pull origin phase16-universal-store
```

### Standard Build, Format, OpenAPI & Test Commands (Windows PowerShell)
```powershell
# 1. Build (must be 0 warnings, 0 errors)
dotnet build "Online Store Application.sln"

# 2. Format & verify formatting gate
dotnet format "Online Store Application.sln" --no-restore --exclude DataLayer/Migrations
dotnet format "Online Store Application.sln" --verify-no-changes --no-restore --exclude DataLayer/Migrations

# 3. Regenerate or verify OpenAPI contract
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/generate-openapi.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/generate-openapi.ps1 -Check

# 4. Run Unit & Integration tests
dotnet test OnlineStore.Tests.Unit/OnlineStore.Tests.Unit.csproj --no-build
dotnet test OnlineStore.Tests.Integration/OnlineStore.Tests.Integration.csproj --no-build

# 5. Run real SQL Server migration & concurrency tests (requires Docker running)
dotnet test OnlineStore.Tests.Migrations/OnlineStore.Tests.Migrations.csproj
dotnet test OnlineStore.Tests.Integration.SqlServer/OnlineStore.Tests.Integration.SqlServer.csproj
```

### Adding an EF Core Migration Without API Startup Hang
Create a temporary `DataLayer/appsettings.json` with a placeholder SQL Server connection string, run `dotnet ef migrations add <Name> --project DataLayer --startup-project DataLayer --no-build`, then delete `DataLayer/appsettings.json`.

### Open Contract Decision (Resolved in Batch 109)
- Pre-existing and Phase 17 domain error codes (`COUPON_NOT_STARTED`, `COUPON_EXPIRED`, `COUPON_NOT_APPLICABLE`, `COUPON_FIRST_ORDER_ONLY`, `SHIPPING_METHOD_NOT_AVAILABLE_IN_PROVINCE`, `INSUFFICIENT_WALLET_BALANCE`, `COD_DISABLED`, `BANK_TRANSFER_DISABLED`, etc.) are now registered in `Application/Exceptions/ErrorCodes.cs` (`ErrorCodes.All`) and committed in `openapi/error-codes.json`.
