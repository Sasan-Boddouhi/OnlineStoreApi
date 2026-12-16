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
- **Build:** `0 Error(s), 0 Warning(s)` (`TreatWarningsAsErrors=true`)
- **Formatting:** `dotnet format "Online Store Application.sln" --verify-no-changes --no-restore --exclude DataLayer/Migrations` passes
- **OpenAPI:** `scripts/generate-openapi.ps1 -Check` passes
- **Unit Tests:** `793/793` passing
- **Integration Tests (SQLite host):** `961/961` passing
- **SQL Server Migration & Concurrency Tests (`OnlineStore.Tests.Migrations` & `OnlineStore.Tests.Integration.SqlServer`):** Written and compiled for every batch (require Docker/Testcontainers to execute locally or in CI).

---

## 3. Next Stage — Phase 17 (Universal Frontend: SSR Storefront + Admin & Seller Panels)

Recommended stack: **Next.js (App Router) + TypeScript + Tailwind CSS (RTL Persian + Vazirmatn font) + TanStack Query + `openapi-typescript` / `openapi-fetch`** generated directly from `openapi/v1.json`.

### Planned Batches (Batches 100–106)

- [ ] **Batch 100 — Frontend Workspace, Generated API Client & Dynamic Theme Shell**
  - Initialize `frontend/` (Next.js App Router, strict TypeScript, RTL `dir="rtl"`, Vazirmatn font, Tailwind CSS variables bound to `StoreSettings.primaryColor` / `secondaryColor`).
  - Add script `npm run gen:api` generating typed schemas from `../openapi/v1.json`.
  - Implement BFF/API client wrapper handling JWT access/refresh tokens (`HttpOnly` cookies), `X-Cart-Session` for guest carts, `Idempotency-Key` headers, and standardized `ProblemDetails` Persian error display.
  - Server-side layout loader reading `GET /api/v1/store/settings`, `GET /api/v1/storefront/menus`, and `GET /api/v1/categories/tree` (setting dynamic `<title>`, favicon, logo, footer contact, Enamad, social links, and `storeMode`).

- [ ] **Batch 101 — Storefront Home & Static CMS Pages**
  - Home page (`/`): Hero Slider (`HeroSlider`), Category Strip (`CategoryStrip`), On-Sale Products rail (`hasDiscount=true&sort=discount`), Newest Products rail (`sort=newest`), Mid Promo banners (`MidPromo`), Top Rated rail (`sort=rating`).
  - Mega-menu header + mobile drawer driven by `GET /api/v1/categories/tree` and `GET /api/v1/storefront/menus`.
  - Static CMS pages (`/pages/[slug]`) driven by `GET /api/v1/storefront/pages/{slug}` (About, Return Policy, Terms, FAQ).

- [ ] **Batch 102 — Universal Category & Search Listing with Dynamic Faceted Sidebar**
  - Routes: `/categories/[slug]` and `/products` (search & browse).
  - Breadcrumbs from `GET /api/v1/categories/by-slug/{slug}`.
  - Dynamic filter sidebar driven entirely by `GET /api/v1/products/facets` — automatically renders:
    - Price range slider (`minPrice` / `maxPrice`)
    - In-Stock & On-Sale toggles (`inStock`, `hasDiscount`)
    - Brand checklist with counts (`brands[]`)
    - Attribute facets by `dataType`: Color swatches (`ColorSwatch`), Multi-select checkboxes (`Select`/`MultiSelect`), Numeric range (`Number` with `unit`), Boolean switches (`Boolean`).
  - URL-synchronized query state (`?q=&minPrice=&maxPrice=&hasDiscount=&attrs=&sort=&pageNumber=`) + Persian sort bar (`newest`, `price_asc`, `price_desc`, `discount`, `rating`).

- [ ] **Batch 103 — Product Detail Page (PDP)**
  - Route: `/products/[slug]` (`GET /api/v1/products/by-slug/{slug}`, SSR metadata & JSON-LD structured data for SEO).
  - Image gallery filtered/highlighted by selected variant (`ProductImage.variantId`).
  - Variant selector (Color swatches, Size pills, Voltage/Specs options), live price + compare-at strikethrough price + `%` discount badge.
  - Multi-vendor offer comparison box (shown automatically when `storeMode === 'Marketplace'` and `sellerCount > 1`; clean single Buy button in `SingleVendor` mode).
  - Structured specs table (`specs[]`), Size Guide / Spec Sheet modal (`sizeGuideOrSpecJson`), verified-buyer reviews + rating summary, Wishlist heart toggle, and "Notify me when back in stock" modal (`POST /api/v1/products/variants/{variantId}/stock-alert`).

- [ ] **Batch 104 — Auth, Cart, Checkout, Payment & Customer Account**
  - OTP registration (`auth/otp/send` → `auth/otp/verify` → `auth/register`), password login, forgot/reset password, and active session management (`/account/sessions`).
  - Slide-over cart + `/cart` page with live **Free Shipping progress bar** (`freeShippingThresholdRial`), guest-to-user merge (`POST /api/v1/carts/merge`).
  - Checkout page (`/checkout`): saved address picker, shipping method selector, coupon code preview via `POST /api/v1/carts/quote`, idempotent `POST /api/v1/carts/checkout` + `POST /api/v1/payments/initiate` → Zarinpal redirect + `/payment/callback` verification screen.
  - Customer Account (`/account`): Orders list & detail, printable Order Receipt (`GET /api/v1/orders/{id}/receipt`), Return Request submission, Saved Addresses, Wishlist, and Stock Alerts.

- [ ] **Batch 105 — Dynamic Admin Panel (`/admin/*`)**
  - Store Settings & Branding editor (`PUT /api/v1/admin/store/settings`) including live `SingleVendor` ↔ `Marketplace` toggle and Free Shipping threshold.
  - One-click Niche Catalog Preset launcher (`clothing`, `tools`).
  - Nested Category Tree manager, Global Attribute & Category Template manager.
  - Product Studio: rich description editor, variant builder, direct SingleVendor price/compare-at/stock quick-offer editor, variant-linked image uploader, and dynamic Category-Inherited Specs form.
  - Operations: Orders, Return Requests, Coupons, Shipping Methods, Brands, Reviews moderation, Storefront CMS (Banners, Static Pages, Menus), Audit Logs, and Payments.

- [ ] **Batch 106 — Marketplace Seller Panel & Full-Stack Docker Compose**
  - Conditional `/seller/*` portal (hidden when `storeMode === 'SingleVendor'`): Seller onboarding & KYC submission, Listings & Inventory management, Parcel shipping/delivery (`sellers/orders`), Seller self-service orders/debts/statement (`sellers/me/*`), and Payouts.
  - Multi-stage `frontend/Dockerfile` + adding `frontend` service and reverse-proxy routing into `docker-compose.store.yml`.

---

## 4. Portable Development Guide (Working From Any Machine)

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

### Open Contract Decision (Pending Confirmation)
- Pre-existing domain error codes such as `COUPON_NOT_STARTED` and `COUPON_EXPIRED` are returned by services but are not yet registered in `Application/Exceptions/ErrorCodes.cs` (`ErrorCodes.All` / `openapi/error-codes.json`). Adding them is a documented contract update and should be done only when explicitly approved.
