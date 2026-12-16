# راهنمای استقرار و فروش White-Label (Phase 16)

این راهنما نشان می‌دهد چگونه در کمتر از ۵ دقیقه یک فروشگاه مستقل (تک‌فروشنده یا مارکت‌پلیس) برای هر صنف — از جمله **پوشاک**، **ابزارآلات**، **لوازم دیجیتال** یا هر حوزهٔ دیگر — برای خودتان یا مشتریان خریدار راه‌اندازی کنید.

## ۱. مدل استقرار
هر مشتری یا فروشگاه روی یک پشتهٔ Docker کاملاً ایزوله (دیتابیس SQL Server اختصاصی، Redis اختصاصی، Volume آپلود اختصاصی و تنظیمات برندینگ اختصاصی) اجرا می‌شود (`docker-compose.store.yml`).

- **حالت `SingleVendor` (تک‌فروشنده):** تمام مسیرهای ثبت‌نام فروشنده، KYC، داشبورد فروشندگان و تسویه‌حساب فروشنده با کد `409 MARKETPLACE_DISABLED` بسته می‌شوند. ادمین با یک فراخوانی ساده (`PUT /api/v1/products/{productId}/variants/{variantId}/offer`) قیمت، قیمت خط‌خورده و موجودی کالا را مستقیم روی فروشندهٔ رسمی فروشگاه ثبت می‌کند.
- **حالت `Marketplace` (چندفروشنده):** کل زنجیرهٔ ثبت‌نام فروشنده، احراز هویت KYC، انبار فروشنده، سفارش چندفروشنده، کمیسیون، بدهی بازپس‌گیری و تسویه‌حساب فعال است.
- تغییر حالت و هویت بصری بدون استقرار مجدد، از طریق `PUT /api/v1/admin/store/settings` انجام می‌شود.

## ۲. گام‌های راه‌اندازی یک فروشگاه تازه

### گام ۱ — ساخت فایل محیطی مشتری
```bash
cp .env.store.example .env.client-tools
```
مقادیر کلیدی `.env.client-tools` را ویرایش کنید:
- `STORE_SLUG`: شناسهٔ یکتای کانتینرها و Volumeها (مثلاً `pars-tools`)
- `STORE_MODE`: `SingleVendor` یا `Marketplace`
- `STORE_NAME` و `CURRENCY_LABEL` (`ریال` یا `تومان`)
- رمزهای `MSSQL_SA_PASSWORD`، `APP_DB_PASSWORD`، `MIGRATION_DB_PASSWORD`، `JWT_KEY`، `OTP_HMAC_KEY`
- تنظیمات درگاه پرداخت (`ZARINPAL_MERCHANT_ID`، `PAYMENT_CALLBACK_URL`) و `CORS_ORIGIN_0`
- مشخصات انبار مرکزی (`PLATFORM_WAREHOUSE_*`) و مدیر ارشد اولیه (`SUPERADMIN_PHONE` / `SUPERADMIN_PASSWORD`)

### گام ۲ — ایجاد پایگاه داده و کاربران کم‌دسترس (یک‌بار در اولین استقرار)
```bash
docker compose -f docker-compose.store.yml --env-file .env.client-tools --profile setup run --rm db-init
```

### گام ۳ — اجرای مایگریشن و بالا آوردن API
```bash
docker compose -f docker-compose.store.yml --env-file .env.client-tools up -d --build
```
سرویس `migrator` به‌صورت خودکار تمام مایگریشن‌ها (از جمله Phase 16) را اجرا می‌کند و سپس `api` روی پورت تنظیم‌شده آمادهٔ سرویس‌دهی می‌شود.

### گام ۴ — اعمال برندینگ، پریست صنفی و صفحات ثابت
اسکریپت `scripts/bootstrap-store.ps1` فروشگاه را با یک دستور آمادهٔ فروش می‌کند:

**نمونه ۱ — فروشگاه تخصصی پوشاک (تک‌فروشنده):**
```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/bootstrap-store.ps1 `
  -BaseUrl "http://127.0.0.1:5000" `
  -AdminPhone "09120000001" `
  -AdminPassword "YourAdminPassword!" `
  -StoreName "بوتیک پوشاک آریا" `
  -StoreMode "SingleVendor" `
  -PrimaryColor "#111827" `
  -FreeShippingThresholdRial 15000000 `
  -Preset "clothing" `
  -SeedDefaultPages
```

**نمونه ۲ — فروشگاه تخصصی ابزارآلات (تک‌فروشنده یا مارکت‌پلیس):**
```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/bootstrap-store.ps1 `
  -BaseUrl "http://127.0.0.1:5000" `
  -AdminPhone "09120000001" `
  -AdminPassword "YourAdminPassword!" `
  -StoreName "ابزارآلات صنعتی پارس" `
  -StoreMode "SingleVendor" `
  -PrimaryColor "#EA580C" `
  -FreeShippingThresholdRial 30000000 `
  -Preset "tools" `
  -SeedDefaultPages
```

## ۳. نقشهٔ بوت فرانت‌اند (Phase 17)
فرانت‌اند (مثلاً Next.js SSR برای سئو + پنل مدیریت) هنگام بارگذاری اولیه این مسیرهای عمومی را می‌خواند:
1. `GET /api/v1/store/settings` — نام، لوگو، رنگ‌های تم، نماد اعتماد، شبکه‌های اجتماعی، آستانهٔ ارسال رایگان و `storeMode`
2. `GET /api/v1/storefront/menus?location=Header` و `GET /api/v1/categories/tree` — مگامنو و درخت دسته‌بندی چندسطحی
3. `GET /api/v1/storefront/banners?placement=HeroSlider` — اسلایدر و بنرهای زمان‌بندی‌شدهٔ صفحهٔ اول
4. `GET /api/v1/products?...` + `GET /api/v1/products/facets?...` — صفحهٔ دسته‌بندی/جست‌وجو با فیلترهای چندبُعدی پویا برای هر صنف
5. `GET /api/v1/products/by-slug/{slug}` — صفحهٔ محصول شامل مسیر ناوبری (`categoryPath`)، گالری واریانت (`variantId`)، مشخصات فنی (`specs`)، راهنمای سایز (`sizeGuideOrSpecJson`) و درصد تخفیف (`maxDiscountPercent`)
6. `GET /api/v1/storefront/pages/{slug}` — صفحات ثابت (درباره ما، قوانین، رویه بازگشت کالا)