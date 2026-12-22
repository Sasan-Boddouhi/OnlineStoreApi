namespace Application.Exceptions;

/// <summary>Batch 53 (API-04/06): یک ورودی از رجیستری کد خطا؛ کد ماشینی، وضعیت HTTP و پیام فارسی پیش‌فرض.</summary>
public sealed record ErrorCodeInfo(string Code, int Status, string Message);

/// <summary>
/// Batch 53 (API-04/06): رجیستری یگانهٔ کدهای خطای لایهٔ pipeline (احراز هویت، مسیریابی، پرس‌وجو، خطای داخلی).
/// هر کد فقط یک وضعیت HTTP دارد؛ سرویس‌ها باید از ثابت‌های این کلاس استفاده کنند، نه رشتهٔ خام.
/// </summary>
public static class ErrorCodes
{
    public static readonly ErrorCodeInfo Unauthenticated = new("UNAUTHENTICATED", 401, "برای دسترسی باید وارد حساب کاربری شوید.");
    public static readonly ErrorCodeInfo TokenExpired = new("TOKEN_EXPIRED", 401, "اعتبار نشست شما به پایان رسیده است. لطفاً توکن را تازه‌سازی کنید.");
    public static readonly ErrorCodeInfo TokenInvalid = new("TOKEN_INVALID", 401, "توکن ارسال‌شده معتبر نیست.");
    public static readonly ErrorCodeInfo SessionRevoked = new("SESSION_REVOKED", 401, "نشست شما لغو شده است. لطفاً دوباره وارد شوید.");
    public static readonly ErrorCodeInfo Forbidden = new("FORBIDDEN", 403, "شما اجازهٔ انجام این عملیات را ندارید.");
    public static readonly ErrorCodeInfo NotFound = new("NOT_FOUND", 404, "مورد درخواستی یافت نشد.");
    public static readonly ErrorCodeInfo RouteNotFound = new("ROUTE_NOT_FOUND", 404, "مسیر درخواستی وجود ندارد.");
    public static readonly ErrorCodeInfo MethodNotAllowed = new("METHOD_NOT_ALLOWED", 405, "این متد HTTP برای مسیر درخواستی مجاز نیست.");
    public static readonly ErrorCodeInfo UnsupportedMediaType = new("UNSUPPORTED_MEDIA_TYPE", 415, "نوع محتوای درخواست پشتیبانی نمی‌شود.");
    public static readonly ErrorCodeInfo InvalidQuery = new("INVALID_QUERY", 400, "پارامترهای فیلتر یا مرتب‌سازی معتبر نیستند.");
    public static readonly ErrorCodeInfo ValidationError = new("VALIDATION_ERROR", 422, "یک یا چند ورودی معتبر نیست.");
    public static readonly ErrorCodeInfo ConcurrencyConflict = new("CONCURRENCY_CONFLICT", 409, "تغییرات هم‌زمان رخ داده است. لطفاً دوباره تلاش کنید.");
    public static readonly ErrorCodeInfo DuplicateRecord = new("DUPLICATE_RECORD", 409, "رکوردی با همین مشخصات قبلاً ثبت شده است.");
    public static readonly ErrorCodeInfo ResourceInUse = new("RESOURCE_IN_USE", 409, "این مورد در بخش‌های دیگر استفاده شده است و قابل حذف نیست.");
    public static readonly ErrorCodeInfo RateLimitExceeded = new("RATE_LIMIT_EXCEEDED", 429, "تعداد درخواست‌های شما بیش از حد مجاز است.");
    public static readonly ErrorCodeInfo InternalError = new("INTERNAL_ERROR", 500, "خطای غیرمنتظره‌ای رخ داد. لطفاً بعداً دوباره تلاش کنید.");
    public static readonly ErrorCodeInfo PayoutOnHold = new("PAYOUT_ON_HOLD", 409, "این تسویه هنوز در دورهٔ نگه‌داشت است و قابل پرداخت نیست.");
    public static readonly ErrorCodeInfo PayoutNetChanged = new("PAYOUT_NET_CHANGED", 409, "مبلغ خالص تسویه تغییر کرده است؛ فهرست را تازه کنید.");
    public static readonly ErrorCodeInfo UserIsSystem = new("USER_IS_SYSTEM", 409, "این حساب سیستمی است و قابل تغییر نیست.");
    public static readonly ErrorCodeInfo PlatformWarehouseExists = new("PLATFORM_WAREHOUSE_EXISTS", 409, "انبار پلتفرم از قبل وجود دارد.");

    // Batch 46 (N9): تأیید شماره با OTP.
    public static readonly ErrorCodeInfo OtpInvalid = new("OTP_INVALID", 422, "کد تأیید نادرست است یا دیگر معتبر نیست.");
    public static readonly ErrorCodeInfo OtpExpired = new("OTP_EXPIRED", 422, "کد تأیید منقضی شده است. کد تازه درخواست کنید.");
    public static readonly ErrorCodeInfo OtpTooManyAttempts = new("OTP_TOO_MANY_ATTEMPTS", 429, "تعداد تلاش‌های نادرست بیش از حد مجاز است. کد تازه درخواست کنید.");
    public static readonly ErrorCodeInfo PhoneNotVerified = new("PHONE_NOT_VERIFIED", 422, "شماره موبایل تأیید نشده است. ابتدا کد تأیید را وارد کنید.");
    public static readonly ErrorCodeInfo OtpSendUnavailable = new("OTP_SEND_UNAVAILABLE", 503, "ارسال پیامک تأیید در حال حاضر ممکن نیست. لطفاً بعداً تلاش کنید.");

    // Batch 45c: مقدار هر قلم تابع واحد کالاست (Application.Common.Helpers.OrderQuantity).
    public static readonly ErrorCodeInfo QuantityInvalidForUnit = new("QUANTITY_INVALID_FOR_UNIT", 422, "مقدار برای واحد این کالا مجاز نیست: کالای عددی فقط عدد صحیح ۱ یا بیشتر، کالای وزنی و حجمی حداکثر دو رقم اعشار.");

    // Batch 47 (SEC-03، F-12): کندسازی ورود به‌جای قفل ۱۵ دقیقه‌ای، تغییر رمز و مدیریت نشست‌ها.
    public static readonly ErrorCodeInfo TooManyAttempts = new("TOO_MANY_ATTEMPTS", 429, "تعداد تلاش‌های ناموفق زیاد است. لطفاً پس از چند لحظه دوباره تلاش کنید.");
    public static readonly ErrorCodeInfo CurrentPasswordInvalid = new("CURRENT_PASSWORD_INVALID", 400, "رمز عبور فعلی نادرست است.");
    public static readonly ErrorCodeInfo SessionNotFound = new("SESSION_NOT_FOUND", 404, "نشست یافت نشد.");

    // Batch 50 (CEO-03): تسویه فقط با حساب بانکی وارسی‌شده.
    public static readonly ErrorCodeInfo SellerBankAccountRequired = new("SELLER_BANK_ACCOUNT_REQUIRED", 409, "حساب بانکی فروشنده ثبت یا تأیید نشده است؛ تسویه ممکن نیست.");

    // Batch 56 (SEC-17): نسخهٔ کلاینت قدیمی است.
    public static readonly ErrorCodeInfo AppUpdateRequired = new("APP_UPDATE_REQUIRED", 426, "نسخهٔ برنامهٔ شما قدیمی است؛ لطفاً به‌روزرسانی کنید.");

    // Batch 56 (SEC-18): تازه‌سازی توکن از دستگاه دیگری؛ نشست باطل می‌شود.
    public static readonly ErrorCodeInfo SessionDeviceMismatch = new("SESSION_DEVICE_MISMATCH", 401, "درخواست تازه‌سازی از دستگاه دیگری است؛ نشست باطل شد.");

    // Phase 16 (Batch 94): حالت مارکت‌پلیس غیرفعال است (فروشگاه در حالت تک‌فروشنده است).
    public static readonly ErrorCodeInfo MarketplaceDisabled = new("MARKETPLACE_DISABLED", 409, "حالت مارکت‌پلیس در این فروشگاه غیرفعال است.");

    // Phase 17 (Batch 109): کدهای خطای دامنه برای کوپن، ارسال، کیف پول، عملیات گروهی و روش‌های پرداخت.
    public static readonly ErrorCodeInfo CouponNotStarted = new("COUPON_NOT_STARTED", 422, "این کد تخفیف هنوز فعال نشده است.");
    public static readonly ErrorCodeInfo CouponExpired = new("COUPON_EXPIRED", 422, "کد تخفیف منقضی شده است.");
    public static readonly ErrorCodeInfo CouponLimitReached = new("COUPON_LIMIT_REACHED", 422, "ظرفیت استفاده از این کد تخفیف به پایان رسیده است.");
    public static readonly ErrorCodeInfo CouponMinAmountNotMet = new("COUPON_MIN_AMOUNT_NOT_MET", 422, "مبلغ سفارش کمتر از حداقل مجاز برای این کد تخفیف است.");
    public static readonly ErrorCodeInfo CouponFirstOrderOnly = new("COUPON_FIRST_ORDER_ONLY", 422, "این کد تخفیف فقط برای اولین سفارش قابل استفاده است.");
    public static readonly ErrorCodeInfo CouponNotApplicable = new("COUPON_NOT_APPLICABLE", 422, "این کد تخفیف شامل کالاهای موجود در سبد خرید شما نمی‌شود.");
    public static readonly ErrorCodeInfo InvalidCoupon = new("INVALID_COUPON", 422, "کد تخفیف معتبر نیست.");
    public static readonly ErrorCodeInfo ShippingMethodNotAvailableInProvince = new("SHIPPING_METHOD_NOT_AVAILABLE_IN_PROVINCE", 422, "این روش ارسال برای استان انتخاب‌شده در دسترس نیست.");
    public static readonly ErrorCodeInfo DuplicatePriceTier = new("DUPLICATE_PRICE_TIER", 422, "حداقل تعداد در پلکان‌های قیمت نباید تکراری باشد.");
    public static readonly ErrorCodeInfo BulkFilterRequired = new("BULK_FILTER_REQUIRED", 422, "برای عملیات گروهی، حداقل یک فیلتر الزامی است.");
    public static readonly ErrorCodeInfo BulkPriceBelowMinimum = new("BULK_PRICE_BELOW_MINIMUM", 422, "قیمت جدید کمتر از حداقل مجاز است.");
    public static readonly ErrorCodeInfo OutboxNotFailed = new("OUTBOX_NOT_FAILED", 409, "فقط پیام‌های ناموفق (Failed) قابل ارسال مجدد هستند.");
    public static readonly ErrorCodeInfo InvalidWalletAmount = new("INVALID_WALLET_AMOUNT", 422, "مبلغ تراکنش کیف پول باید عدد صحیح و معتبر ریال باشد.");
    public static readonly ErrorCodeInfo InsufficientWalletBalance = new("INSUFFICIENT_WALLET_BALANCE", 409, "موجودی کیف پول کافی نیست.");
    public static readonly ErrorCodeInfo CodDisabled = new("COD_DISABLED", 409, "پرداخت در محل در این فروشگاه فعال نیست.");
    public static readonly ErrorCodeInfo BankTransferDisabled = new("BANK_TRANSFER_DISABLED", 409, "پرداخت کارت‌به‌کارت در این فروشگاه فعال نیست.");
    public static readonly ErrorCodeInfo OrderNotBankTransfer = new("ORDER_NOT_BANK_TRANSFER", 409, "روش پرداخت این سفارش کارت‌به‌کارت نیست.");

    // Phase 18 (Batch 118) — نرخ ارز و خرید با لینک از خارج.
    public static readonly ErrorCodeInfo ProxyOrdersDisabled = new("PROXY_ORDERS_DISABLED", 409, "ماژول خرید با لینک از خارج در این فروشگاه فعال نیست.");
    public static readonly ErrorCodeInfo ExchangeRateUnavailable = new("EXCHANGE_RATE_UNAVAILABLE", 409, "نرخ ارز درخواستی هنوز تنظیم نشده یا در دسترس نیست.");
    public static readonly ErrorCodeInfo ExchangeRateInvalid = new("EXCHANGE_RATE_INVALID", 422, "مقدار نرخ ارز نامعتبر است.");
    public static readonly ErrorCodeInfo ProxyOrderInvalidState = new("PROXY_ORDER_INVALID_STATE", 409, "وضعیت فعلی سفارش خرید خارجی اجازهٔ این عملیات را نمی‌دهد.");
    public static readonly ErrorCodeInfo ProxyQuoteExpired = new("PROXY_QUOTE_EXPIRED", 409, "مهلت اعتبار پیش‌فاکتور و قفل نرخ ارز به پایان رسیده است؛ لطفاً پیش‌فاکتور تازه دریافت کنید.");
    public static readonly ErrorCodeInfo ProxyDomainNotAllowed = new("PROXY_DOMAIN_NOT_ALLOWED", 422, "این دامنه در فهرست فروشگاه‌های مجاز برای سفارش لینکی نیست.");
    public static readonly ErrorCodeInfo ProxyUrlInvalid = new("PROXY_URL_INVALID", 422, "نشانی محصول معتبر نیست؛ باید با http یا https شروع شود.");

    /// <summary>همهٔ ورودی‌های ثبت‌شده؛ منبع تولید <c>openapi/error-codes.json</c>.</summary>
    public static IReadOnlyList<ErrorCodeInfo> All { get; } = new[]
    {
        Unauthenticated, TokenExpired, TokenInvalid, SessionRevoked, Forbidden, NotFound, RouteNotFound,
        MethodNotAllowed, UnsupportedMediaType, InvalidQuery, ValidationError, ConcurrencyConflict,
        DuplicateRecord, ResourceInUse, RateLimitExceeded, InternalError,
        PayoutOnHold, PayoutNetChanged, UserIsSystem, PlatformWarehouseExists,
        OtpInvalid, OtpExpired, OtpTooManyAttempts, PhoneNotVerified, OtpSendUnavailable,
        QuantityInvalidForUnit,
        TooManyAttempts, CurrentPasswordInvalid, SessionNotFound,
        SellerBankAccountRequired, AppUpdateRequired, SessionDeviceMismatch,
        MarketplaceDisabled,
        CouponNotStarted, CouponExpired, CouponLimitReached, CouponMinAmountNotMet,
        CouponFirstOrderOnly, CouponNotApplicable, InvalidCoupon,
        ShippingMethodNotAvailableInProvince, DuplicatePriceTier,
        BulkFilterRequired, BulkPriceBelowMinimum, OutboxNotFailed,
        InvalidWalletAmount, InsufficientWalletBalance,
        CodDisabled, BankTransferDisabled, OrderNotBankTransfer,
        ProxyOrdersDisabled, ExchangeRateUnavailable, ExchangeRateInvalid,
        ProxyOrderInvalidState, ProxyQuoteExpired, ProxyDomainNotAllowed, ProxyUrlInvalid
    };

    /// <summary>کد پیش‌فرض یک وضعیت HTTP برای پاسخ‌های بدون کد صریح (MVC)؛ فقط وضعیت‌هایی که دقیقاً یک ورودی عمومی دارند.</summary>
    public static ErrorCodeInfo? ForStatus(int status) => status switch
    {
        401 => Unauthenticated,
        403 => Forbidden,
        404 => NotFound,
        405 => MethodNotAllowed,
        415 => UnsupportedMediaType,
        500 => InternalError,
        _ => null
    };

    public static ErrorCodeInfo? Find(string code) =>
        All.FirstOrDefault(e => string.Equals(e.Code, code, StringComparison.Ordinal));

    /// <summary>نشانی <c>type</c> در ProblemDetails؛ URN پایدار به‌جای میزبان جایگزین.</summary>
    public static string TypeUri(string code) => $"urn:onlinestore:error:{code.ToLowerInvariant().Replace('_', '-')}";
}