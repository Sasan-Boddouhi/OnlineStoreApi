"use client";

import { useEffect, useState } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import Link from "next/link";
import {
  AlertCircle,
  CheckCircle2,
  Clock,
  Globe,
  Link2,
  Loader2,
  Scale,
  ShieldCheck,
  Sparkles
} from "lucide-react";
import type { ExchangeRatePublic, InspectUrlResult, ProxyOrder, ProxyOrderConfig, ProxyQuote } from "@/lib/api-types";
import { apiRequest, ApiError } from "@/lib/client-api";
import { formatForeign, formatNumberFa, formatToman, extractRelativeMinutes } from "@/lib/money";
import { useApp } from "./AppProvider";

const QUICK_SIZES = ["XS", "S", "M", "L", "XL", "XXL", "38", "39", "40", "41", "42", "43", "44"];
const QUICK_COLORS = [
  { name: "مشکی", hex: "#171717" },
  { name: "سفید", hex: "#FAFAFA" },
  { name: "کرم / بژ", hex: "#D6C5B3" },
  { name: "سرمه‌ای", hex: "#1E293B" },
  { name: "زرشکی", hex: "#8F2D3A" },
  { name: "زیتونی", hex: "#556B2F" }
];

export function TurkeyCalculatorClient({
  initialConfig,
  initialRates
}: {
  initialConfig: ProxyOrderConfig | null;
  initialRates: ExchangeRatePublic[];
}) {
  const router = useRouter();
  const searchParams = useSearchParams();
  const { user } = useApp();

  const [config] = useState(initialConfig);
  const [rates] = useState(initialRates);

  const [productUrl, setProductUrl] = useState(searchParams.get("url") || "");
  const [inspecting, setInspecting] = useState(false);
  const [inspectResult, setInspectResult] = useState<InspectUrlResult | null>(null);
  const [productTitle, setProductTitle] = useState("");
  const [productImageUrl, setProductImageUrl] = useState("");

  const [currencyCode, setCurrencyCode] = useState(
    initialConfig?.allowedCurrencies?.[0] || "TRY"
  );
  const [unitForeignPrice, setUnitForeignPrice] = useState(searchParams.get("price") || "200");
  const [quantity, setQuantity] = useState(1);
  const [estimatedWeightGrams, setEstimatedWeightGrams] = useState(1000);
  const [selectedSize, setSelectedSize] = useState("");
  const [selectedColor, setSelectedColor] = useState("");
  const [customerNotes, setCustomerNotes] = useState("");

  const [shippingFullName, setShippingFullName] = useState("");
  const [shippingPhoneNumber, setShippingPhoneNumber] = useState("");
  const [shippingProvince, setShippingProvince] = useState("تهران");
  const [shippingCity, setShippingCity] = useState("تهران");
  const [shippingAddress, setShippingAddress] = useState("");
  const [shippingPostalCode, setShippingPostalCode] = useState("");

  const [quote, setQuote] = useState<ProxyQuote | null>(null);
  const [quoteLoading, setQuoteLoading] = useState(false);
  const [quoteError, setQuoteError] = useState<string | null>(null);

  const [submitting, setSubmitting] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);

  useEffect(() => {
    if (user) {
      const displayName = (user.fullName || `${user.firstName || ""} ${user.lastName || ""}`).trim();
      if (!shippingFullName && displayName) setShippingFullName(displayName);
      if (!shippingPhoneNumber) setShippingPhoneNumber(user.phoneNumber || "");
    }
  }, [user, shippingFullName, shippingPhoneNumber]);

  const handleInspect = async (urlOverride?: string) => {
    const target = (urlOverride ?? productUrl).trim();
    if (!target) return;
    setInspecting(true);
    setInspectResult(null);
    setSubmitError(null);
    try {
      const data = await apiRequest<InspectUrlResult>("/api/v1/proxy-orders/inspect-url", {
        method: "POST",
        body: JSON.stringify({ url: target })
      });
      setInspectResult(data);
      if (data.title) setProductTitle(data.title);
      if (data.imageUrl) setProductImageUrl(data.imageUrl);
      if (data.currencyCode && config?.allowedCurrencies.includes(data.currencyCode)) {
        setCurrencyCode(data.currencyCode);
      }
      if (data.price && data.price > 0) {
        setUnitForeignPrice(String(data.price));
      }
    } catch (err) {
      setInspectResult({
        detected: false,
        normalizedUrl: target,
        domain: "",
        messageFa: err instanceof ApiError ? err.message : "بررسی خودکار لینک ناموفق بود؛ قیمت را دستی وارد کنید."
      });
    } finally {
      setInspecting(false);
    }
  };

  useEffect(() => {
    const urlParam = searchParams.get("url");
    if (urlParam && config?.enabled) {
      void handleInspect(urlParam);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // Debounced server-side quote calculation
  useEffect(() => {
    if (!config?.enabled) return;
    const priceNum = Number(unitForeignPrice);
    if (!priceNum || priceNum <= 0) {
      setQuote(null);
      setQuoteError(null);
      return;
    }

    const timer = setTimeout(async () => {
      setQuoteLoading(true);
      setQuoteError(null);
      try {
        const res = await apiRequest<ProxyQuote>("/api/v1/proxy-orders/quote", {
          method: "POST",
          body: JSON.stringify({
            currencyCode,
            unitForeignPrice: priceNum,
            quantity,
            estimatedWeightGrams
          })
        });
        setQuote(res);
      } catch (err) {
        setQuote(null);
        setQuoteError(err instanceof ApiError ? err.message : "خطا در محاسبهٔ پیش‌فاکتور");
      } finally {
        setQuoteLoading(false);
      }
    }, 320);

    return () => clearTimeout(timer);
  }, [config?.enabled, currencyCode, unitForeignPrice, quantity, estimatedWeightGrams]);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setSubmitError(null);

    if (!user) {
      router.push(`/auth?next=${encodeURIComponent(`/turkey${productUrl ? `?url=${encodeURIComponent(productUrl)}` : ""}`)}`);
      return;
    }

    const priceNum = Number(unitForeignPrice);
    if (!productUrl.trim()) return setSubmitError("لطفاً لینک محصول را وارد کنید.");
    if (!priceNum || priceNum <= 0) return setSubmitError("لطفاً قیمت ارزی معتبر وارد کنید.");
    if (!shippingFullName.trim() || !shippingAddress.trim() || !shippingPhoneNumber.trim()) {
      return setSubmitError("نام گیرنده، شماره موبایل و نشانی تحویل در ایران الزامی است.");
    }

    setSubmitting(true);
    try {
      const created = await apiRequest<ProxyOrder>("/api/v1/proxy-orders", {
        method: "POST",
        body: JSON.stringify({
          productUrl: productUrl.trim(),
          productTitle: productTitle.trim() || null,
          productImageUrl: productImageUrl.trim() || null,
          selectedSize: selectedSize.trim() || null,
          selectedColor: selectedColor.trim() || null,
          customerNotes: customerNotes.trim() || null,
          quantity,
          estimatedWeightGrams,
          currencyCode,
          unitForeignPrice: priceNum,
          shippingFullName: shippingFullName.trim(),
          shippingPhoneNumber: shippingPhoneNumber.trim(),
          shippingProvince: shippingProvince.trim() || null,
          shippingCity: shippingCity.trim() || null,
          shippingAddress: shippingAddress.trim(),
          shippingPostalCode: shippingPostalCode.trim() || null
        })
      });
      router.push(`/account/proxy-orders/${created.proxyOrderId}`);
    } catch (err) {
      setSubmitError(err instanceof ApiError ? err.message : "ثبت سفارش با خطا مواجه شد.");
    } finally {
      setSubmitting(false);
    }
  };

  if (!config?.enabled) {
    return (
      <div className="mx-auto max-w-2xl px-4 py-20 text-center">
        <div className="card p-10">
          <Globe className="mx-auto h-12 w-12 text-ink-faint" />
          <h1 className="mt-4 text-xl font-extrabold text-ink">سرویس خرید با لینک در حال حاضر غیرفعال است</h1>
          <p className="mt-2 text-sm text-ink-muted">
            مدیر فروشگاه می‌تواند این قابلیت را از بخش «تنظیمات فروشگاه» پنل مدیریت فعال کند.
          </p>
          <div className="mt-6 flex justify-center gap-3">
            <Link href="/products" className="btn-primary">مشاهدهٔ فروشگاه موجود</Link>
            <Link href="/admin/settings" className="btn-secondary">تنظیمات مدیریت</Link>
          </div>
        </div>
      </div>
    );
  }

  return (
    <div className="bg-surface-warm/60 pb-16">
      {/* Editorial Top Header Band */}
      <div className="border-b border-line bg-white">
        <div className="mx-auto flex max-w-7xl flex-wrap items-end justify-between gap-6 px-4 py-8 sm:py-10">
          <div>
            <span className="inline-flex items-center gap-1.5 rounded-full bg-brand-soft px-3.5 py-1 text-[11px] font-extrabold text-brand">
              <Sparkles className="h-3.5 w-3.5" />
              سرویس اختصاصی خرید مستقیم از ترکیه
            </span>
            <h1 className="mt-3 text-2xl font-black text-ink sm:text-4xl">
              محاسبه‌گر و ثبت سفارش با لینک محصول
            </h1>
            <p className="mt-2 max-w-2xl text-sm leading-7 text-ink-muted">
              لینک محصول از ترندیول، زارا، منگو یا هر فروشگاه دیگر را وارد کنید تا دقیقاً ببینید چقدر باید
              کارت‌به‌کارت کنید؛ بلافاصله پس از ثبت، شماره کارت نمایش داده می‌شود.
            </p>
          </div>

          <div className="flex flex-wrap gap-2.5">
            {rates
              .filter((r) => config.allowedCurrencies.includes(r.currencyCode))
              .map((r) => (
                <div key={r.currencyCode} className="rounded-2xl border border-line bg-surface-warm px-4 py-2.5 text-xs">
                  <div className="text-[11px] text-ink-muted">{r.displayNameFa} ({r.currencyCode})</div>
                  <div className="mt-0.5 text-sm font-black text-ink tabular-nums">
                    {r.effectiveRateRial > 0 ? formatToman(r.effectiveRateRial) : "تنظیم نشده"}
                  </div>
                  <div className="text-[10px] text-ink-faint">{extractRelativeMinutes(r.updatedAtUtc)}</div>
                </div>
              ))}
          </div>
        </div>
      </div>

      <form onSubmit={handleSubmit} className="mx-auto mt-8 grid max-w-7xl gap-6 px-4 lg:grid-cols-12">
        {/* Main 3-Step Studio */}
        <div className="space-y-6 lg:col-span-8">
          {/* Step 1: URL */}
          <div className="rounded-2xl border border-line bg-white p-6 shadow-editorial">
            <h2 className="mb-4 flex items-center gap-2.5 text-base font-black text-ink">
              <span className="flex h-7 w-7 items-center justify-center rounded-full bg-ink text-xs font-black text-white">۱</span>
              لینک محصول در سایت ترکیه / خارج
            </h2>
            <div className="flex flex-col gap-2.5 sm:flex-row">
              <div className="relative flex-1">
                <Link2 className="pointer-events-none absolute right-3.5 top-1/2 h-4 w-4 -translate-y-1/2 text-ink-faint" />
                <input
                  type="url"
                  dir="ltr"
                  required
                  value={productUrl}
                  onChange={(e) => setProductUrl(e.target.value)}
                  placeholder="https://www.trendyol.com/..."
                  className="input-field py-3 pl-4 pr-10 text-left placeholder:text-right"
                />
              </div>
              <button
                type="button"
                onClick={() => handleInspect()}
                disabled={inspecting || !productUrl.trim()}
                className="btn-dark whitespace-nowrap py-3"
              >
                {inspecting ? <Loader2 className="h-4 w-4 animate-spin" /> : <Globe className="h-4 w-4" />}
                بررسی خودکار لینک
              </button>
            </div>

            {inspectResult && (
              <div
                className={`mt-4 flex items-start gap-3 rounded-xl border p-3.5 text-xs leading-6 ${
                  inspectResult.detected && inspectResult.price
                    ? "border-emerald-200 bg-emerald-50 text-emerald-900"
                    : "border-amber-200 bg-amber-50 text-amber-900"
                }`}
              >
                {inspectResult.detected && inspectResult.price ? (
                  <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0" />
                ) : (
                  <AlertCircle className="mt-0.5 h-4 w-4 shrink-0" />
                )}
                <div className="flex-1">
                  {inspectResult.storeName && (
                    <span className="ml-2 inline-block rounded bg-white px-2 py-0.5 font-bold" dir="ltr">
                      {inspectResult.storeName}
                    </span>
                  )}
                  <span>{inspectResult.messageFa}</span>
                </div>
                {productImageUrl && (
                  <img src={productImageUrl} alt="" className="h-14 w-14 shrink-0 rounded-lg border border-white object-cover" />
                )}
              </div>
            )}

            <div className="mt-4 flex flex-wrap gap-1.5" dir="ltr">
              {config.popularStores.slice(0, 8).map((s) => (
                <span key={s} className="rounded-full border border-line bg-surface-warm px-3 py-1 text-[11px] font-semibold text-ink-muted">
                  {s}
                </span>
              ))}
            </div>
          </div>

          {/* Step 2: Price, Currency, Weight, Quick Size/Color */}
          <div className="rounded-2xl border border-line bg-white p-6 shadow-editorial">
            <h2 className="mb-4 flex items-center gap-2.5 text-base font-black text-ink">
              <span className="flex h-7 w-7 items-center justify-center rounded-full bg-ink text-xs font-black text-white">۲</span>
              قیمت ارزی و مشخصات لباس / کفش
            </h2>
            <div className="grid gap-4 sm:grid-cols-3">
              <div>
                <label className="mb-1.5 block text-xs font-bold text-ink">قیمت هر عدد (در سایت مبدأ)</label>
                <input
                  type="number"
                  step="0.01"
                  min="0.01"
                  required
                  dir="ltr"
                  value={unitForeignPrice}
                  onChange={(e) => setUnitForeignPrice(e.target.value)}
                  className="input-field py-3 text-left text-base font-bold tabular-nums"
                  placeholder="مثلاً 200"
                />
              </div>
              <div>
                <label className="mb-1.5 block text-xs font-bold text-ink">واحد ارز</label>
                <select
                  value={currencyCode}
                  onChange={(e) => setCurrencyCode(e.target.value)}
                  className="input-field py-3 font-semibold"
                >
                  {config.allowedCurrencies.map((c) => (
                    <option key={c} value={c}>
                      {c === "TRY" ? "لیر ترکیه (TRY)" : c === "USD" ? "دلار آمریکا (USD)" : c === "EUR" ? "یورو (EUR)" : c}
                    </option>
                  ))}
                </select>
              </div>
              <div>
                <label className="mb-1.5 block text-xs font-bold text-ink">تعداد</label>
                <input
                  type="number"
                  min={1}
                  max={50}
                  value={quantity}
                  onChange={(e) => setQuantity(Math.max(1, Number(e.target.value) || 1))}
                  className="input-field py-3 font-bold tabular-nums"
                />
              </div>
            </div>

            {/* Weight presets */}
            <div className="mt-5">
              <label className="mb-2 flex items-center gap-1.5 text-xs font-bold text-ink">
                <Scale className="h-3.5 w-3.5 text-brand" />
                وزن تقریبی هر عدد (برای برآورد باربری بین‌المللی)
              </label>
              <div className="flex flex-wrap gap-2">
                {config.weightPresets.map((preset) => (
                  <button
                    key={preset.grams}
                    type="button"
                    onClick={() => setEstimatedWeightGrams(preset.grams)}
                    className={`rounded-xl border px-3.5 py-2 text-xs font-semibold transition ${
                      estimatedWeightGrams === preset.grams
                        ? "border-ink bg-ink text-white"
                        : "border-line bg-white text-ink-muted hover:border-ink hover:text-ink"
                    }`}
                  >
                    {preset.label}
                  </button>
                ))}
              </div>
            </div>

            {/* Quick Clothing & Shoe Sizes */}
            <div className="mt-5 grid gap-5 sm:grid-cols-2">
              <div>
                <label className="mb-2 block text-xs font-bold text-ink">انتخاب سریع سایز (یا تایپ دلخواه)</label>
                <div className="mb-2 flex flex-wrap gap-1.5" dir="ltr">
                  {QUICK_SIZES.map((s) => (
                    <button
                      key={s}
                      type="button"
                      onClick={() => setSelectedSize(s)}
                      className={`rounded-lg border px-2.5 py-1 text-[11px] font-bold transition ${
                        selectedSize === s
                          ? "border-brand bg-brand text-white"
                          : "border-line bg-surface-warm text-ink-muted hover:border-ink hover:text-ink"
                      }`}
                    >
                      {s}
                    </button>
                  ))}
                </div>
                <input
                  value={selectedSize}
                  onChange={(e) => setSelectedSize(e.target.value)}
                  className="input-field text-xs"
                  placeholder="سایز انتخابی (مثلاً L یا 42)"
                />
              </div>

              <div>
                <label className="mb-2 block text-xs font-bold text-ink">رنگ موردنظر</label>
                <div className="mb-2 flex flex-wrap gap-1.5">
                  {QUICK_COLORS.map((c) => (
                    <button
                      key={c.name}
                      type="button"
                      onClick={() => setSelectedColor(c.name)}
                      className={`inline-flex items-center gap-1.5 rounded-lg border px-2.5 py-1 text-[11px] font-semibold transition ${
                        selectedColor === c.name
                          ? "border-brand bg-brand-soft text-brand"
                          : "border-line bg-white text-ink-muted hover:border-ink"
                      }`}
                    >
                      <span className="h-3 w-3 rounded-full border border-black/15" style={{ backgroundColor: c.hex }} />
                      {c.name}
                    </button>
                  ))}
                </div>
                <input
                  value={selectedColor}
                  onChange={(e) => setSelectedColor(e.target.value)}
                  className="input-field text-xs"
                  placeholder="رنگ دلخواه..."
                />
              </div>
            </div>

            <div className="mt-4 grid gap-4 sm:grid-cols-2">
              <div>
                <label className="mb-1.5 block text-xs font-bold text-ink">نام محصول (اختیاری)</label>
                <input
                  value={productTitle}
                  onChange={(e) => setProductTitle(e.target.value)}
                  className="input-field text-xs"
                  placeholder="مثلاً کتانی نایک Air Force سفید"
                />
              </div>
              <div>
                <label className="mb-1.5 block text-xs font-bold text-ink">یادداشت برای خریدار در ترکیه</label>
                <input
                  value={customerNotes}
                  onChange={(e) => setCustomerNotes(e.target.value)}
                  className="input-field text-xs"
                  placeholder="مثلاً اگر سایز ۴۲ نبود لغو شود"
                />
              </div>
            </div>
          </div>

          {/* Step 3: Shipping Address in Iran */}
          <div className="rounded-2xl border border-line bg-white p-6 shadow-editorial">
            <h2 className="mb-4 flex items-center gap-2.5 text-base font-black text-ink">
              <span className="flex h-7 w-7 items-center justify-center rounded-full bg-ink text-xs font-black text-white">۳</span>
              نشانی تحویل در ایران
            </h2>
            <div className="grid gap-4 sm:grid-cols-2">
              <div>
                <label className="mb-1.5 block text-xs font-bold text-ink">نام و نام خانوادگی</label>
                <input required value={shippingFullName} onChange={(e) => setShippingFullName(e.target.value)} className="input-field" />
              </div>
              <div>
                <label className="mb-1.5 block text-xs font-bold text-ink">شماره موبایل</label>
                <input required dir="ltr" value={shippingPhoneNumber} onChange={(e) => setShippingPhoneNumber(e.target.value)} placeholder="0912..." className="input-field text-left tabular-nums" />
              </div>
              <div>
                <label className="mb-1.5 block text-xs font-bold text-ink">استان</label>
                <input value={shippingProvince} onChange={(e) => setShippingProvince(e.target.value)} className="input-field" />
              </div>
              <div>
                <label className="mb-1.5 block text-xs font-bold text-ink">شهر</label>
                <input value={shippingCity} onChange={(e) => setShippingCity(e.target.value)} className="input-field" />
              </div>
              <div className="sm:col-span-2">
                <label className="mb-1.5 block text-xs font-bold text-ink">نشانی کامل پستی</label>
                <textarea required rows={2} value={shippingAddress} onChange={(e) => setShippingAddress(e.target.value)} className="input-field" placeholder="خیابان، کوچه، پلاک، واحد" />
              </div>
              <div>
                <label className="mb-1.5 block text-xs font-bold text-ink">کد پستی (اختیاری)</label>
                <input dir="ltr" value={shippingPostalCode} onChange={(e) => setShippingPostalCode(e.target.value)} className="input-field text-left tabular-nums" />
              </div>
            </div>
          </div>
        </div>

        {/* Sticky Dark Luxury Receipt Card */}
        <aside className="lg:col-span-4">
          <div className="sticky top-32 overflow-hidden rounded-3xl bg-brand-dark p-6 text-white shadow-editorial-lg">
            <div className="flex items-center justify-between">
              <h3 className="text-base font-black">خلاصهٔ مبلغ قابل کارت‌به‌کارت</h3>
              <span className="rounded-full bg-white/10 px-2.5 py-0.5 text-[10px] font-bold text-amber-300">
                تومان
              </span>
            </div>
            <p className="mt-1 text-xs text-stone-400">
              زمان تخمینی تحویل: {formatNumberFa(config.estimatedDeliveryDaysMin)} تا {formatNumberFa(config.estimatedDeliveryDaysMax)} روز کاری
            </p>

            <div className="mt-5 space-y-3 border-t border-white/10 pt-4 text-sm">
              {quoteLoading && (
                <div className="flex items-center gap-2 text-xs text-stone-300">
                  <Loader2 className="h-4 w-4 animate-spin text-amber-300" />
                  در حال محاسبهٔ دقیق روی سرور...
                </div>
              )}

              {quoteError && (
                <div className="rounded-xl border border-red-400/30 bg-red-500/15 p-3 text-xs leading-6 text-red-200">
                  {quoteError}
                </div>
              )}

              {quote && (
                <>
                  <ReceiptRow
                    label={`مبلغ کالا (${formatForeign(quote.foreignTotal, quote.currencyCode)})`}
                    value={formatToman(quote.itemsRial)}
                  />
                  <ReceiptRow
                    label={`نرخ اعمال‌شده هر ${quote.currencyCode}`}
                    value={formatToman(quote.effectiveRateRial)}
                    muted
                  />
                  <ReceiptRow
                    label={`کارمزد خرید و سفارش (${formatNumberFa(quote.serviceFeePercent)}٪)`}
                    value={formatToman(quote.serviceFeeRial)}
                  />
                  <ReceiptRow
                    label={`برآورد حمل بین‌المللی (${formatNumberFa(quote.estimatedWeightGrams)} گرم)`}
                    value={formatToman(quote.estimatedShippingRial)}
                  />

                  <div className="border-t border-dashed border-white/20 pt-4">
                    <div className="flex items-baseline justify-between">
                      <span className="text-sm font-bold text-stone-200">مبلغ نهایی واریز:</span>
                      <span className="text-2xl font-black text-amber-300 tabular-nums">
                        {formatToman(quote.totalPayableRial)}
                      </span>
                    </div>
                  </div>

                  {quote.rateIsStale && (
                    <div className="rounded-xl border border-amber-400/30 bg-amber-500/10 p-2.5 text-[11px] leading-5 text-amber-200">
                      نرخ ارز ممکن است قدیمی باشد؛ ادمین پیش از خرید مبلغ نهایی را بازبینی می‌کند.
                    </div>
                  )}

                  <div className="flex items-center gap-1.5 text-[11px] text-stone-400">
                    <Clock className="h-3.5 w-3.5 text-amber-300" />
                    نرخ ارز به مدت {formatNumberFa(config.quoteExpiryMinutes)} دقیقه پس از ثبت قفل می‌شود.
                  </div>
                </>
              )}
            </div>

            {submitError && (
              <div className="mt-4 rounded-xl border border-red-400/30 bg-red-500/15 p-3 text-xs leading-6 text-red-200">
                {submitError}
              </div>
            )}

            <button
              type="submit"
              disabled={submitting || !quote}
              className="btn-primary mt-6 w-full py-4 text-sm font-extrabold"
            >
              {submitting ? <Loader2 className="h-4 w-4 animate-spin" /> : null}
              {user ? "ثبت سفارش و دریافت شماره کارت" : "ورود و دریافت شماره کارت"}
            </button>

            <div className="mt-4 flex items-start gap-2 rounded-xl bg-white/5 p-3 text-[11px] leading-5 text-stone-300">
              <ShieldCheck className="mt-0.5 h-4 w-4 shrink-0 text-emerald-400" />
              <span>
                بلافاصله پس از ثبت، شماره کارت فروشگاه نمایش داده می‌شود؛ تصویر فیش را آپلود کنید تا ادمین تأیید و خرید را انجام دهد.
              </span>
            </div>
          </div>
        </aside>
      </form>
    </div>
  );
}

function ReceiptRow({ label, value, muted }: { label: string; value: string; muted?: boolean }) {
  return (
    <div className={`flex items-center justify-between gap-2 ${muted ? "text-xs text-stone-400" : "text-stone-100"}`}>
      <span>{label}</span>
      <span className="font-bold tabular-nums">{value}</span>
    </div>
  );
}
