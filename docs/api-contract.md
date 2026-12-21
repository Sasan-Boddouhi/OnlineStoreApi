# API contract (OpenAPI)

`openapi/v1.json` is the machine-readable contract of API v1. It is generated from the code and committed; CI fails when the committed file differs from the generated one. `openapi/error-codes.json` lists every machine-readable error `code` (Batch 53).

## Regenerate

```powershell
pwsh scripts/generate-openapi.ps1          # rewrite openapi/v1.json
pwsh scripts/generate-openapi.ps1 -Check   # exit 1 if the committed file is stale (used by CI)
```

The script builds the API, starts it in the `Testing` environment with placeholder settings (no database or Redis is contacted) and runs `dotnet swagger tofile` (Swashbuckle CLI, pinned in `.config/dotnet-tools.json`). The CLI needs the .NET 9 runtime next to .NET 8 (`DOTNET_ROLL_FORWARD=LatestMajor` is set by the script).

## Contract freeze v1 (Batch 69)

The v1 contract is frozen as of Batch 69. `openapi/v1.json` and `openapi/error-codes.json` are regenerated from the code, committed, and checked in CI. No tag is created by this freeze; breaking changes now require a new API version.

**API changes since contract v0** (client-facing summary):

- **Serialization (Batch 55).** System.Text.Json only (Newtonsoft removed); dates are UTC ISO-8601 with `Z`; enums are PascalCase strings in requests and responses (a numeric or unknown value is 422); money is whole Rial in JSON (fractional money in a request is 422).
- **Auth (Batches 46, 47, 56).** Two-step registration via OTP (`auth/otp/send`, `auth/otp/verify`, then `auth/register` with `phoneVerificationToken`); phone normalisation to `09xxxxxxxxx`; login throttling (429 `TOO_MANY_ATTEMPTS`) instead of a hard lock; session list/revoke (`auth/sessions`) and refresh device binding (401 `SESSION_DEVICE_MISMATCH`); `auth/me` returns the user's permissions; `X-Client-Platform`/`X-App-Version` are honoured (426 `APP_UPDATE_REQUIRED`).
- **Authorization (Batch 57).** Permission-based policies replace role-name checks; the permission codes are `admin.full`, `catalog.products.write`, `users.manage`, `employees.manage`, `orders.read`, `seller.manage`, `finance.read`.
- **Removed surfaces (Batch 58).** The payment webhook, manual invoice/inventory writes, and the employee API are gone; routes are lowercase per action.
- **Paging (Batch 59).** List endpoints return `pagedResult` (`items`, `pageNumber`, `pageSize`, `totalCount`, `totalPages`, `hasPrevious`, `hasNext`).
- **Products (Batch 61).** `price`, `barcode`, `imageUrl` and `expirationDate` are removed from product bodies; `ProductDto` exposes `slug`, `minPrice`, `inStock`, `sellerCount` and `primaryImageUrl`; `GET products/by-slug/{slug}`.
- **Orders (Batch 62).** `orderNumber`, address snapshot fields, `customerNote`, `paidAtUtc`, `cancelledAtUtc`; `OrderDetailsDto` adds `groups[]`, `payment`, `canCancel`, `canRequestReturn` and `returnDeadlineUtc`.
- **Checkout (Batch 63).** `POST carts/quote`; `addressId` on checkout with an ownership check; `Idempotency-Key` header on checkout and payment initiate; payment idempotency scoped per order.
- **Returns (Batch 64).** Parcel-level return requests with seller/admin decision, partial reversal and partial refund. Another customer's order answers 404 (not 403) so the API does not reveal that it exists; approval and refund confirmation are also posted to the finance ledger (`ReturnRefundRequested`/`ReturnRefundConfirmed`).
- **Seller and admin self-service (Batches 65, 66).** `sellers/me/orders|debts|statement`; `SellerDto.commissionRate`; admin `payments`, `audit-logs`, order filters (date/phone/order number) and `coupons/{id}/usage`. The statement's `payouts[]` carries each payout's hold date, gross and net amount and debt offset, plus aggregate `pendingPayoutsNet`/`pendingPayoutDebtOffset`.
- **Typed responses (Batch 68).** Every action returns `ActionResult<T>`/`ActionResult` with `ProducesResponseType`; every async action accepts a `CancellationToken`; domain errors are mapped centrally to ProblemDetails (local try/catch and redundant ModelState checks removed).
- **v1.1 (Batch 71).** `orderItemDto.description` is removed (it was always null); a `description` sent in the add-item body is ignored. The payment, refresh-token and session internals of the same batch are not part of the contract.
- **Coupons and reviews (Batch 72).** Coupons gain `discountType` (`Percentage` | `FixedAmount`), `fixedAmount` and `startsAtUtc`; a coupon outside its window answers 422 (`COUPON_NOT_STARTED` before the start, `COUPON_EXPIRED` after the end). Review bodies gain `status` (`Pending` | `Approved` | `Rejected`); `isApproved` is kept for one release and equals `status == Approved`. Additive.
- **v1.1 — Employee removal (Batch 73).** `UserDto.userType` and the `UserType` enum schema are removed (breaking in v1.1). Staff roles use RBAC `Role`/`UserRole`; JWT claims and `auth/me` are unchanged (never included `userType`). Migration `Phase15_Batch73_RemoveEmployeeModule`.
- **v1.1 — Order receipt (Batch 74).** `GET orders/{id}/receipt` returns the informal `OrderReceiptDto` with sequential `receiptNumber` (`RCP-00000001` from `dbo.OrderReceiptSequence`; legacy `INV-*` numbers preserved), `isOfficialInvoice: false`, accurate `subTotalAmount`/`discountAmount`/`shippingAmount`/`totalAmount`, zero VAT fields (`vatRate: 0`, `vatAmount: 0`), `status` (`Unpaid` | `Paid` | `Overdue` | `Cancelled` | `Credited`), `creditedAmount`, `paymentReference`, and per-seller `groups[]`. Read-only `invoices/{id}`, `invoices/by-order/{orderId}`, and `invoices/my` remain aliases for one release returning `OrderReceiptDto` (**breaking** replacement of `InvoiceDto`). Migration `Phase15_Batch74_OrderReceipt`.
- **Phase 16 — Universal White-Label Storefront & Catalog (Batches 94–99, additive).**
  - **StoreSettings & Dual Mode (Batch 94):** `GET store/settings`, `PUT admin/store/settings`, `AppConfigDto.storeMode` (`SingleVendor` | `Marketplace`), `MarketplaceOnly` guard (`409 MARKETPLACE_DISABLED` in `SingleVendor` mode), direct single-vendor offer endpoint `PUT products/{productId}/variants/{variantId}/offer`, and `freeShippingThresholdRial` applied in both `carts/quote` and `carts/checkout`. Migration `Phase16_Batch94_StoreSettingsAndMode`.
  - **Multi-Level Nested Categories (Batch 95):** `ProductCategory` gains `parentCategoryId`, unique `slug`, `materializedPath`, `depth`, `displayOrder`, `imageUrl`, `iconUrl`, `metaTitle`, `metaDescription`; `GET categories/tree` returns recursive `children[]` (keeping `subcategories[]`); `GET categories/by-slug/{slug}` returns full `breadcrumbs[]`; `GET products?categoryId=` matches the entire descendant subtree and populates `ProductDto.categoryPath`. Migration `Phase16_Batch95_NestedCategories`.
  - **Category Attribute Templates, Product Specs & Niche Presets (Batch 96):** `/api/v1/attributes` CRUD + options, `/api/v1/categories/{categoryId}/attributes` (with tree inheritance), `/api/v1/products/{productId}/specs` (`GET`/`PUT`), and idempotent niche presets `POST admin/catalog/apply-preset/{clothing|tools}`. Migration `Phase16_Batch96_AttributeTemplatesAndSpecs`.
  - **Faceted Search & Rich Catalog (Batch 97):** `GET products/facets`, Persian search normalization (`ي`→`ی`, `ك`→`ک`, digits), `GET products` gains `minPrice`, `maxPrice`, `hasDiscount`, `attrs=code:v1,v2;...`, and sorts `price_asc` | `price_desc` | `discount`; `Product` gains `shortDescription`, `fullDescription`, `metaTitle`, `metaDescription`, `sizeGuideOrSpecJson`; `ProductVariant` gains `weightGrams`/`lengthCm`/`widthCm`/`heightCm`; `ProductImage` gains optional `variantId`; `SellerProduct` gains `compareAtPrice`/`saleStartsAtUtc`/`saleEndsAtUtc` (projected as `minCompareAtPrice`/`maxDiscountPercent`). Migration `Phase16_Batch97_RichCatalogVariantImagesAndPricing`.
  - **Storefront CMS, Wishlist & Back-in-Stock Alerts (Batch 98):** Public `/api/v1/storefront/banners`, `/api/v1/storefront/pages/{slug}`, `/api/v1/storefront/menus` + Admin CRUD; `/api/v1/wishlist` CRUD; `/api/v1/products/variants/{variantId}/stock-alert` + `/api/v1/stock-alerts/my` wired into `InventoryService.AddStockAsync` to enqueue `Stock.Available` SMS messages in the transactional outbox when stock transitions from `0` to `> 0`. Migration `Phase16_Batch98_StorefrontCmsAndEngagement`.
  - **White-Label Turnkey Kit (Batch 99):** `docker-compose.store.yml`, `.env.store.example`, `scripts/bootstrap-store.ps1`, and `docs/white-label-setup.md`.
- **Phase 17 — Universal Backend Expansion (Batches 100–106, additive).**
  - **Admin Analytics & Operations Dashboard (Batch 100):** `GET admin/analytics/overview`, `GET admin/analytics/sales-series`, `GET admin/analytics/top-products`, `GET admin/analytics/low-stock` (`AdminOnly`).
  - **Merchandising & 5 Niche Presets (Batch 101):** `ProductCollection` (`/api/v1/collections`, `/api/v1/collections/{slug}`, `/api/v1/admin/collections`, `PUT collections/{id}/products`), `ProductTag` (`/api/v1/tags`, `PUT products/{productId}/tags`, `GET products?tag=`, `ProductDto.tags[]`), `ProductRelation` (`GET/PUT products/{productId}/related` with automatic same-category fallback), plus 3 new idempotent presets (`electronics`, `cosmetics`, `home`) alongside `clothing` and `tools`. Migration `Phase17_Batch101_MerchandisingCollectionsTagsRelations`.
  - **Product Q&A & Fast Search Autocomplete (Batch 102):** `/api/v1/products/{productId}/questions`, `/api/v1/questions/{questionId}/answers`, `/api/v1/answers/{answerId}/helpful`, Admin moderation `/api/v1/admin/questions` + `moderate` actions; `GET /api/v1/search/suggest` with Persian text normalization across categories, brands, and products. Migration `Phase17_Batch102_ProductQuestionsAndAnswers`.
  - **Targeted Coupons, Province/Weight Shipping Zones & Wholesale Price Tiers (Batch 103):** `Coupon` gains optional `categoryId` (with descendant matching), `brandId`, `productId`, and `firstOrderOnly`; `ShippingMethodZone` endpoints (`GET/PUT/DELETE shipping-methods/{id}/zones/{provinceId}`) override `baseCost`/`costPerKg`/`estimatedDays`/`isAvailable` per province and apply `ceil(totalWeightGrams / 1000) * costPerKg` in `carts/quote` and `carts/checkout` (accepting optional `provinceId` or resolving from `addressId`); `SellerProductPriceTier` endpoints (`GET/PUT listings/{id}/price-tiers`) apply tiered wholesale unit prices across cart, quote, and checkout. Migration `Phase17_Batch103_TargetedCouponsShippingZonesAndPriceTiers`.
  - **Bulk Catalog Ops, CSV Exports, Outbox Monitor & SEO Sitemap (Batch 104):** `POST admin/catalog/bulk-price` (with `dryRun`, percentage/fixed delta, optional `compareAtPrice` sync and `roundingStepRial`), `POST admin/catalog/bulk-stock`, UTF-8 BOM CSV exports `GET admin/exports/orders` and `GET admin/exports/products`, Outbox monitor & manual retry `GET admin/outbox` (masked phones) and `POST admin/outbox/{id}/retry`, and anonymous dynamic SEO feed `GET storefront/sitemap`.
  - **Customer Wallet / Store Credit & Order Status Timeline (Batch 105):** `GET wallet/me`, `GET admin/wallets/{userId}`, `POST admin/wallets/{userId}/adjust` (idempotent `deduplicationKey`, `RowVersion` concurrency guard); `carts/quote` and `carts/checkout` accept `useWalletBalance` (supporting partial wallet + gateway remainder or 100% wallet auto-confirmation); `OrderDto` adds `walletAmountUsed` and `gatewayPayableAmount`; cancelling/returning an order atomically refunds `walletAmountUsed` once; `GET orders/{id}/timeline` returns chronological `OrderStatusHistoryDto[]` (cross-tenant 404). Migration `Phase17_Batch105_WalletAndOrderTimeline`.
  - **Wallet Accounting, Receipt, Outbox & Analytics Fixes (Batch 107):** Full-wallet checkout now emits a `Paid` receipt (`Invoice`), `Order.Paid` outbox SMS, and balanced `WalletOrderPaid`/`WalletOrderRefunded` ledger entries using the `CustomerWallet` account (combined wallet + gateway payments also debit `CustomerWallet` with zero `Unallocated`); `OrderDetailsDto` populates `walletAmountUsed`, `gatewayPayableAmount`, and `isPaid`; `AbandonedOrder` guards wallet-paid orders; `AdminAnalyticsOverviewDto.pendingOperations` adds `pendingProductQuestions` and includes wallet refunds in `refundsTotalRial`.
  - **Admin Media Upload, Passwordless OTP Login, Contact Form & COD/Bank-Transfer (Batch 108):** `POST admin/media/upload` and `DELETE admin/media`; `OtpPurpose.Login` and `POST auth/otp/login` (anti-enumeration 200 with no SMS for inactive/system accounts, single-use OTP); public `POST storefront/contact` + Admin `GET admin/contact-messages` / `PATCH admin/contact-messages/{id}`; `StoreSettings` adds `enableCod`, `enableBankTransfer`, and `bankTransferInstructions`; `Order` adds `paymentMethod` (`OnlineGateway` | `Wallet` | `CashOnDelivery` | `BankTransfer`), `bankTransferReceiptReference`, `bankTransferReceiptUrl`, and `bankTransferSubmittedAtUtc`; `POST orders/{id}/bank-transfer/receipt` (owner) and `POST orders/{id}/bank-transfer/confirm` (admin, posts balanced `BankTransferConfirmed` ledger entry, marks receipt `Paid`, enqueues `Order.Paid` SMS). Migration `Phase17_Batch108_ContactAndAlternativePayments`.
  - **Domain Error-Code Registry Freeze (Batch 109):** Registered coupon, shipping-zone, price-tier, bulk-ops, outbox, wallet, COD, and bank-transfer domain codes in `ErrorCodes.All` and regenerated `openapi/error-codes.json` + `openapi/v1.json`.
  - **Audit Hardening — BankTransfer/COD Ledger, Wallet Partial Returns, Receipt Upload & Rate Limits (Batch 110):** Reversing a confirmed `BankTransfer` or collected `COD` order now posts balanced `BankTransferRefunded`/`CodRefunded` ledger entries (crediting `CustomerRefundPayable` and `CustomerWallet`); delivering a `COD` order records `paidAtUtc`, marks the receipt `Paid`, posts `CodCollected`, and enqueues `Order.Paid` SMS; `AdminAnalytics` excludes unpaid `COD` orders from `paidOrders`/`grossSalesRial`; approved returns on fully wallet-paid orders automatically refund the wallet; `POST orders/{id}/bank-transfer/receipt/upload` lets owners upload a receipt image directly, and `receiptImageUrl` strictly validates local upload path or `https://`; added `PublicSubmission` (`contact`, `stock-alert`) and `CartMutation` rate limits; `BulkUpdateStockAsync` runs in a single transaction with ownership enforcement on negative deltas; `LocalStorageService` checks actual `bytesRead`.
- **Audit Hardening — Wallet Double-Refund Guard, Multi-Vendor COD Sequencing, Bulk-Price Ownership, Quote/Receipt/CSV Parity (Batch 111):** Order reversals and partial return approvals now subtract prior `OrderCancelRefund`/`ReturnRefund` wallet transactions so a partial return followed by cancel/return can never double-refund (and `PostWalletOrderRefundedAsync` scales proportionally); explicit `PaymentMethod = Wallet` checkout now rejects insufficient balances with 409 `INSUFFICIENT_WALLET_BALANCE`; multi-vendor `COD` deliveries defer `SellerGroupDelivered` ledger entries and `SellerPayout` creation until the final parcel is delivered and `CodCollected` is posted; `BulkUpdatePricesAsync` enforces `SellerManage` or `IsStoreDefault` ownership matching bulk stock; `CartQuoteRequest` accepts optional `paymentMethod` so `COD`/`BankTransfer` partial-wallet previews match checkout; `OrderReceiptDto` exposes `paymentMethod`, `walletAmountUsed`, `gatewayPayableAmount` and falls back `paymentReference` to `BankTransferReceiptReference`/`WALLET`/`COD`; `GET admin/exports/orders` appends `PaymentMethod,WalletAmountUsedRial,PaidAtUtc`; `MergeAnonymousCartAsync` runs inside a single transaction; `.env.store.example` defaults `CURRENCY_LABEL=ریال` with explicit Rial-to-Toman guidance.
- **Security, SingleVendor Fulfillment & Production Readiness (Batch 112):** Revoked platform-wide `orders.read` from the `Seller` role (migration `Phase17_Batch112_RevokeSellerOrdersRead`) and tightened `POST orders/{id}/cancel` admin override to `admin.full` (closing cross-tenant order IDOR); added `POST orders/{id}/ship` (`AdminOnly`, works in both `SingleVendor` and `Marketplace`); moved uploaded bank-transfer receipts to private storage outside `wwwroot` served via authenticated `GET orders/{id}/bank-transfer/receipt/file` (with rate-limited upload and automatic cleanup of superseded receipts); enforced fail-closed `deviceId` binding on `POST auth/refresh`; revoked active sessions and refresh tokens on admin phone-number change; hardened `TokenValidationService` (`IsActive`/`!IsSystem`/`AbsoluteExpiryUtc` + 30s JWT `ClockSkew`), `LoginPhonePartitionMiddleware` (last-key-wins on duplicate JSON keys), and `JsonDepthGuardMiddleware` (1 MB `413` cap); fixed `QueryContractExtensions` cache key serialization for `int[]`/`string[]` (eliminating cross-category/cross-attribute cache poisoning) and truncated `hasDiscount` timestamps to minute granularity; added `KavenegarSmsSender` + `Sms:AllowLoggingInProduction`, fixed `docker-compose.store.yml`/`docker-compose.prod.yml` (`BOOTSTRAP_SUPERADMIN_PHONE`, `ReturnTargets__web`), and added `"ready"` tags to `sqlserver`/`redis` health checks.

## Conventions in the document

- **Operation ids** are `{Controller}_{Action}`. An action reachable by a second route gets the suffix `_Alias` on that route (`SellerPayouts_Pay` and `SellerPayouts_Pay_Alias`).
- **Errors.** Every operation lists 400, 404, 409, 422, 429 and 500, plus 401 and 403 when it needs authentication, all as `application/problem+json` with the shared `ProblemDetails` schema (`ValidationProblemDetails` for 400 and 422). Each error response carries `x-error-codes`, the registry codes that use that status.
- **Required members.** A non-nullable C# member is `required`; `string?` and `int?` are optional and `nullable`.
- **Headers.** `X-Cart-Session` on cart operations, `Idempotency-Key` on `payments/initiate` and `carts/checkout` (Batch 63), optional `X-Client-Platform` and `X-App-Version` on every operation.
- **Enums** are PascalCase strings in requests and responses (Batch 55). The schema is `type: string` with the names in `enum`; a numeric value or an unknown name is a 422.
- **Dates** are UTC ISO-8601 with the `Z` marker (Batch 55); the EF model forces `DateTimeKind.Utc` on read and write.
- **Money** is whole Rial in JSON: a money field is written as an integer (`1500000`, never `1500000.00`) and a fractional money value in a request is a 422 (Batch 55). Quantities and percentages stay decimal.
- `/version` (deployment check) is not part of the contract.

## Phone verification and registration (Batch 46)

Registration is a two-step flow (breaking change):

1. `POST auth/otp/send` `{ phoneNumber, purpose? }` (`purpose` 1 = register, the default) → 200 `{ expiresInSeconds, resendAfterSeconds }`. The answer is identical whether or not the phone has an account. The phone is normalised like every other phone (`+98…`, Persian digits → `09xxxxxxxxx`).
2. `POST auth/otp/verify` `{ phoneNumber, code, purpose? }` → 200 `{ verificationToken, expiresInSeconds }`. The token is single-use.
3. `POST auth/register` with the usual body plus `phoneVerificationToken`. The new user has `phoneNumberConfirmed = true` (also on `UserDto`).

Error codes (registered in `openapi/error-codes.json`):

| Code | Status | When |
|---|---|---|
| `OTP_INVALID` | 422 | wrong code, no code requested, code replaced by a newer one or already used |
| `OTP_EXPIRED` | 422 | the code's lifetime (2 minutes) has passed — request a new code |
| `OTP_TOO_MANY_ATTEMPTS` | 429 (`Retry-After`) | five wrong attempts killed the code — request a new code after `Retry-After` |
| `PHONE_NOT_VERIFIED` | 422 | `auth/register` without a valid, unexpired, unused `phoneVerificationToken` for this phone |
| `OTP_SEND_UNAVAILABLE` | 503 (`Retry-After`) | the daily SMS budget is used up or the SMS provider failed |
| `RATE_LIMIT_EXCEEDED` | 429 (`Retry-After`) | send limits: one code per phone per 120 s, 5 per hour, 10 per day; per-IP limits on send and verify |

`USER_PHONE_EXISTS` (409) is only returned after a successful verification, so only the phone's owner learns that an account exists.

## Checkout (Batch 63)

- `POST carts/quote` previews the checkout totals without writing anything. Body `{ couponCode?, shippingMethodId? }`; response `cartQuoteDto` with `items`, `totalItems`, `itemsTotal`, `discountAmount`, `discountCappedByMinimumPayable`, `shippingTotal`, `payableTotal`, `shippingMethodId`, `couponCode`, `couponApplied` and `groups[]` (`sellerId`, `sellerStoreName`, `subTotal`, `discountAmount`, `shippingAmount`). It applies the same stock, quantity, shipping-method and coupon rules as checkout, but creates no order, reserves no stock and does not consume the coupon. It works for guests (`X-Cart-Session`) and signed-in users.
- `POST carts/checkout` accepts `addressId` — the user's saved address. Ownership is checked (`403 ADDRESS_FORBIDDEN`, `404 ADDRESS_NOT_FOUND`) and the order snapshots the saved name, address, province, city and postal code; the free-text `shippingFullName`/`shippingAddress`/`shippingProvince`/`shippingCity`/`shippingPostalCode` are then ignored. `shippingPhoneNumber` is always required because `Address` stores no phone. Without `addressId` the free-text contract is unchanged.
- `Idempotency-Key` is read as a header on both `carts/checkout` and `payments/initiate` (the header wins over the body field). A repeated checkout with the same key returns the first order; a repeated payment initiation returns the first payment.
- Payment idempotency keys are scoped to the order (`UNIQUE(OrderId, IdempotencyKey)`, migration `Phase15_Batch63_PaymentIdempotencyScope`). The same key on a different order creates a separate payment; the previous `IDEMPOTENCY_KEY_REUSED` conflict no longer exists.

## Admin queries (Batch 66)

- `GET payments?state=&gateway=&orderId=&fromUtc=&toUtc=&pageNumber=&pageSize=` (admin) — paged payments, newest first, with the admin-only gateway details (`gatewayFee`, `gatewayFeeType`, `cardPanMasked`).
- `GET audit-logs?userId=&action=&entityName=&entityId=&fromUtc=&toUtc=&pageNumber=&pageSize=` (admin) — append-only audit records, newest first. `action`, `entityName` and `entityId` are exact matches.
- `GET orders/admin` gains `fromUtc`, `toUtc`, `phoneNumber` (normalised to `09xxxxxxxxx`; an invalid number is 422 `INVALID_PHONE_NUMBER`) and `orderNumber` (exact).
- `GET coupons/{id}/usage?pageNumber=&pageSize=` (admin) — the orders that used the coupon, newest first, with `orderId`, `orderNumber`, `orderDate`, `status`, `customerId`, `discountAmount` and `totalAmount`; 404 `COUPON_NOT_FOUND`.
- Migration `Phase15_Batch66_AuditLogIndex` adds `(Action, OccurredOnUtc)`, `(EntityName, EntityId)` and `(UserId, OccurredOnUtc)` indexes to `AuditLog`.

## Seller self-service (Batch 65)

All three endpoints resolve the seller from the token; no seller id is accepted from the route.

- `GET sellers/me/orders?status=&fromUtc=&toUtc=&orderNumber=&pageNumber=&pageSize=` — the current seller's parcels, one row per order/seller group: `orderNumber`, `orderDate`, `orderStatus`, `groupStatus`, `subTotal`, `commissionAmount`, `shippingAmount`, `sellerPayable`, `itemCount`, `carrierName`, `trackingNumber`, `shippedAtUtc`, `deliveredAtUtc`. Filters: `status` (order status), `fromUtc`/`toUtc` (order date) and an exact `orderNumber`.
- `GET sellers/me/debts?settled=&pageNumber=&pageSize=` — the seller's clawback debts with `originalAmount`, `settledAmount`, `remainingAmount`, `isSettled`, `createdAtUtc`, `reason` and the source `orderSellerGroupId`.
- `GET sellers/me/statement?fromUtc=&toUtc=` — `grossSales`, `commission`, `shippingCredited`, `sellerEarnings`, `deliveredOrders`, `payoutsPaid`, `paidPayouts`, `pendingPayouts`, `debtsCreated` and `openDebt`. Without a range, the statement covers all history up to now.
- `SellerDto.commissionRate` (nullable; `null` means the platform default). It is not exposed in `SellerPublicDto`.

## Order receipt and numbering (Batch 74, v1.1)

- **Decision N11:** official tax invoices and non-zero VAT wait for the accountant's rule; at launch orders emit an informal receipt (`isOfficialInvoice = false`, `vatRate = 0`, `vatAmount = 0`).
- **Primary endpoint:** `GET /api/v1/orders/{id}/receipt` (order owner or `orders.read`/`finance.read`; cross-tenant answers 404).
- **Aliases (kept read-only for one release):** `GET /api/v1/invoices/{id}`, `GET /api/v1/invoices/by-order/{orderId}`, and `GET /api/v1/invoices/my` return the same `OrderReceiptDto`. Replacing `InvoiceDto` with `OrderReceiptDto` and adding `InvoiceStatus.Credited` is a **breaking** v1.1 contract change.
- **Sequential numbering:** generated from SQL sequence `dbo.OrderReceiptSequence` formatted as `RCP-00000001`, starting strictly after `MAX(InvoiceId)`; legacy `INV-*` numbers are preserved.
- **Totals and refunds:** `subTotalAmount - discountAmount + shippingAmount + vatAmount == totalAmount`. Cancelling an unpaid order moves the receipt to `Cancelled` (`cancelledAtUtc`); partial return requests or full refunds/returns credit the receipt (`status = Credited`, cumulative `creditedAmount`, `creditedAtUtc`). Migration `Phase15_Batch74_OrderReceipt`.

## Employee removal (Batch 73, v1.1)

- `UserDto.userType` and the OpenAPI `UserType` enum schema are removed; `CreateUser` always creates the `Customer` profile for non-seller/non-admin users as well without accepting or projecting a `userType` discriminator.
- JWT access tokens and `GET auth/me` never emitted a `userType` claim or field and are unchanged.
- `Employee`, `EmployeeType`, and `User.UserType` are removed in migration `Phase15_Batch73_RemoveEmployeeModule` (with data-preservation `THROW` guards before dropping tables after clearing `IsSystem = 1` seed rows; `Down` restores empty tables and `User.UserType` defaulted to `1`).

## Coupons and reviews (Batch 72)

- `CouponDto` and the coupon create/update bodies add `discountType` (`Percentage`, the default, or `FixedAmount`), `fixedAmount` (whole Rial, required when the type is `FixedAmount`) and `startsAtUtc` (optional; `null` means valid immediately). A percentage coupon keeps its existing meaning. A fixed-amount discount is still capped by `maxDiscountAmount`, by the items total and by the gateway minimum, so `payableTotal` never goes below the minimum or negative.
- At checkout and quote, a coupon before `startsAtUtc` answers 422 `COUPON_NOT_STARTED`; after `expiresAtUtc` it answers 422 `COUPON_EXPIRED`.
- `ProductReviewDto` and `SellerReviewDto` add `status` (`Pending` | `Approved` | `Rejected`). `isApproved` is kept for one release and equals `status == Approved`. Rejecting a review moves it to `Rejected`, so it leaves the pending queue and is never counted in the rating cache; only `Approved` reviews are public and counted.
- Migration `Phase15_Batch72_CouponAndReviewStatus` back-fills `Status` from `IsApproved` before dropping the boolean (approved → `Approved`, everything else → `Pending`); `Down` restores `IsApproved` from `Status`.

## Return requests (Batch 64)

A customer can request a return for one delivered parcel (`orderSellerGroupId`) within 7 days of its delivery:

- `POST orders/{orderId}/return-requests` — body `{ orderSellerGroupId, reason, items: [{ orderItemId, quantity }] }`, response `returnRequestDto`. Quantities are checked against the remaining returnable quantity; pending and approved requests reserve it, so two requests can never return more than was bought. `409 RETURN_NOT_ALLOWED` (parcel not delivered), `409 RETURN_WINDOW_CLOSED`, `409 RETURN_QUANTITY_EXCEEDED`, `422 RETURN_ITEM_NOT_IN_GROUP`.
- `GET orders/{orderId}/return-requests` — the customer's requests for that order (an admin sees any order).
- `GET return-requests?status=&pageNumber=&pageSize=` — the seller/admin queue; a seller only sees the parcels they own.
- `POST return-requests/{id}/decision` — body `{ approved, note?, items: [{ returnRequestItemId, restock }] }`, response `returnRequestDto`. Approval registers the returned quantities, restocks an item only when `restock` is true **and** the listing is still sellable (active listing, approved and active seller, active variant and product), marks the parcel — and the order, once every parcel is returned — `Returned`, and records `refundAmount` and `sellerClawbackAmount` (the clawback is returned only to the seller/admin and is `null` for customers). The seller share becomes a `SellerDebt` deducted from later payouts; the parcel shipping is refunded when the whole parcel is returned. Rejection (`approved=false`) changes no stock, payout or debt. `409 RETURN_ALREADY_DECIDED`.
- `POST return-requests/{id}/refund/confirm` (admin) — body `{ bankReference, refundedAtUtc?, note? }` records the manual bank refund; `409 RETURN_REFUND_NOT_PENDING`, `409 RETURN_REFUND_ALREADY_CONFIRMED`.

Partial return refunds are tracked on the return request itself. Full-order refunds still use `POST orders/{id}/return` and the payment refund queue.

## Orders (Batch 62)

`OrderDto` gains `orderNumber` (`OS` + 8 digits, unique), `shippingProvince`, `shippingCity`, `shippingPostalCode`, `customerNote`, `paidAtUtc` and `cancelledAtUtc`. `OrderDetailsDto` additionally returns `groups[]` (one per seller: `sellerName`, `status`, `carrierName`, `trackingNumber`, `shippedAtUtc`, `deliveredAtUtc`, `shippingAmount`, `subTotal`, `items[]`), `payment` (`state`, `paidAtUtc`, `reference`), `canCancel` (true only before the first parcel ships) and `canRequestReturn` / `returnDeadlineUtc` (7 days after the latest delivery).

## Products (Batch 61)

Product bodies no longer carry `price`, `barcode`, `imageUrl` or `expirationDate` (breaking):

- `price`/stock belong to seller listings; `ProductDto` exposes `minPrice` (lowest active, approved-seller listing price, `null` when none), `inStock`, `sellerCount` and `primaryImageUrl` (the gallery image with `IsPrimary`, otherwise the lowest `sortOrder`).
- `barcode` lives on `ProductVariant`; the create body still accepts `barcode` and stores it on the default variant.
- `GET products/by-slug/{slug}` returns the same `ProductDto` for an active product (404 otherwise). `slug` is generated from the name, unique, and regenerated when the name changes.
- The mini-language no longer accepts `price` or `ExpirationDate` as filter fields (`400 INVALID_QUERY`); price filtering is not part of the mini-language.
