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
  const [unitForeignPrice, setUnitForeignPrice] = useState("200");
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
      if (!shippingFullName) setShippingFullName(`${user.firstName || ""} ${user.lastName || ""}`.trim());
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

  // Debounced server-side quote calculation (single source of truth)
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
    }, 350);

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
    <div className="mx-auto max-w-7xl px-4 py-8 sm:py-12">
      {/* Header */}
      <div className="mb-8 flex flex-wrap items-end justify-between gap-4">
        <div>
          <span className="badge bg-brand-soft text-brand">
            <Sparkles className="h-3.5 w-3.5" />
            سفارش مستقیم از سایت‌های ترکیه و خارج
          </span>
          <h1 className="mt-3 text-2xl font-black text-ink sm:text-3xl">
            محاسبه‌گر و ثبت سفارش با لینک محصول
          </h1>
          <p className="mt-2 max-w-2xl text-sm text-ink-muted">
            لینک محصول را وارد کنید؛ اگر سایت مقصد اجازه دهد قیمت را خودکار می‌خوانیم، وگرنه مبلغ را به لیر یا دلار وارد کنید
            تا دقیقاً ببینید چقدر باید کارت‌به‌کارت کنید.
          </p>
        </div>

        {/* Live rates strip */}
        <div className="flex flex-wrap gap-2">
          {rates
            .filter((r) => config.allowedCurrencies.includes(r.currencyCode))
            .map((r) => (
              <div key={r.currencyCode} className="card px-3.5 py-2 text-xs">
                <div className="text-ink-muted">{r.displayNameFa} ({r.currencyCode})</div>
                <div className="mt-0.5 font-extrabold text-ink tabular-nums">
                  {r.effectiveRateRial > 0 ? formatToman(r.effectiveRateRial) : "تنظیم نشده"}
                </div>
                <div className="text-[10px] text-ink-faint">{extractRelativeMinutes(r.updatedAtUtc)}</div>
              </div>
            ))}
        </div>
      </div>

      <form onSubmit={handleSubmit} className="grid gap-6 lg:grid-cols-12">
        {/* Main Form */}
        <div className="space-y-6 lg:col-span-8">
          {/* Step 1: URL */}
          <div className="card p-6">
            <h2 className="mb-4 flex items-center gap-2 text-base font-extrabold text-ink">
              <span className="flex h-6 w-6 items-center justify-center rounded-full bg-brand text-xs text-white">۱</span>
              لینک محصول خارجی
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
                  className="input-field pl-4 pr-10 text-left placeholder:text-right"
                />
              </div>
              <button
                type="button"
                onClick={() => handleInspect()}
                disabled={inspecting || !productUrl.trim()}
                className="btn-dark whitespace-nowrap"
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

            <div className="mt-4 flex flex-wrap gap-1.5">
              {config.popularStores.slice(0, 8).map((s) => (
                <span key={s} className="rounded-full bg-surface-subtle px-2.5 py-1 text-[11px] font-medium text-ink-muted" dir="ltr">
                  {s}
                </span>
              ))}
            </div>
          </div>

          {/* Step 2: Price, Currency, Weight, Variant */}
          <div className="card p-6">
            <h2 className="mb-4 flex items-center gap-2 text-base font-extrabold text-ink">
              <span className="flex h-6 w-6 items-center justify-center rounded-full bg-brand text-xs text-white">۲</span>
              قیمت ارزی، واحد پول و مشخصات لباس/کفش
            </h2>
            <div className="grid gap-4 sm:grid-cols-3">
              <div>
                <label className="mb-1.5 block text-xs font-semibold text-ink">قیمت هر عدد (در سایت مبدأ)</label>
                <input
                  type="number"
                  step="0.01"
                  min="0.01"
                  required
                  dir="ltr"
                  value={unitForeignPrice}
                  onChange={(e) => setUnitForeignPrice(e.target.value)}
                  className="input-field text-left tabular-nums"
                  placeholder="مثلاً 200"
                />
              </div>
              <div>
                <label className="mb-1.5 block text-xs font-semibold text-ink">واحد ارز</label>
                <select
                  value={currencyCode}
                  onChange={(e) => setCurrencyCode(e.target.value)}
                  className="input-field"
                >
                  {config.allowedCurrencies.map((c) => (
                    <option key={c} value={c}>
                      {c === "TRY" ? "لیر ترکیه (TRY)" : c === "USD" ? "دلار آمریکا (USD)" : c === "EUR" ? "یورو (EUR)" : c}
                    </option>
                  ))}
                </select>
              </div>
              <div>
                <label className="mb-1.5 block text-xs font-semibold text-ink">تعداد</label>
                <input
                  type="number"
                  min={1}
                  max={50}
                  value={quantity}
                  onChange={(e) => setQuantity(Math.max(1, Number(e.target.value) || 1))}
                  className="input-field tabular-nums"
                />
              </div>
            </div>

            {/* Weight presets */}
            <div className="mt-5">
              <label className="mb-2 flex items-center gap-1.5 text-xs font-semibold text-ink">
                <Scale className="h-3.5 w-3.5 text-brand" />
                وزن تقریبی هر عدد (برای برآورد حمل بین‌المللی)
              </label>
              <div className="flex flex-wrap gap-2">
                {config.weightPresets.map((preset) => (
                  <button
                    key={preset.grams}
                    type="button"
                    onClick={() => setEstimatedWeightGrams(preset.grams)}
                    className={`rounded-xl border px-3 py-2 text-xs font-medium transition ${
                      estimatedWeightGrams === preset.grams
                        ? "border-brand bg-brand-soft text-brand font-bold"
                        : "border-line bg-white text-ink-muted hover:border-ink/30"
                    }`}
                  >
                    {preset.label}
                  </button>
                ))}
              </div>
            </div>

            <div className="mt-5 grid gap-4 sm:grid-cols-3">
              <div className="sm:col-span-3">
                <label className="mb-1.5 block text-xs font-semibold text-ink">نام محصول (اختیاری)</label>
                <input
                  value={productTitle}
                  onChange={(e) => setProductTitle(e.target.value)}
                  className="input-field"
                  placeholder="مثلاً کتونی نایک Air Force سفید"
                />
              </div>
              <div>
                <label className="mb-1.5 block text-xs font-semibold text-ink">سایز انتخابی</label>
                <input
                  value={selectedSize}
                  onChange={(e) => setSelectedSize(e.target.value)}
                  className="input-field"
                  placeholder="مثلاً L یا 42"
                />
              </div>
              <div>
                <label className="mb-1.5 block text-xs font-semibold text-ink">رنگ</label>
                <input
                  value={selectedColor}
                  onChange={(e) => setSelectedColor(e.target.value)}
                  className="input-field"
                  placeholder="مثلاً مشکی / کرم"
                />
              </div>
              <div>
                <label className="mb-1.5 block text-xs font-semibold text-ink">یادداشت خریدار</label>
                <input
                  value={customerNotes}
                  onChange={(e) => setCustomerNotes(e.target.value)}
                  className="input-field"
                  placeholder="توضیح اضافی..."
                />
              </div>
            </div>
          </div>

          {/* Step 3: Shipping Address in Iran */}
          <div className="card p-6">
            <h2 className="mb-4 flex items-center gap-2 text-base font-extrabold text-ink">
              <span className="flex h-6 w-6 items-center justify-center rounded-full bg-brand text-xs text-white">۳</span>
              اطلاعات گیرنده در ایران
            </h2>
            <div className="grid gap-4 sm:grid-cols-2">
              <div>
                <label className="mb-1.5 block text-xs font-semibold text-ink">نام و نام خانوادگی</label>
                <input required value={shippingFullName} onChange={(e) => setShippingFullName(e.target.value)} className="input-field" />
              </div>
              <div>
                <label className="mb-1.5 block text-xs font-semibold text-ink">شماره موبایل</label>
                <input required dir="ltr" value={shippingPhoneNumber} onChange={(e) => setShippingPhoneNumber(e.target.value)} placeholder="0912..." className="input-field text-left tabular-nums" />
              </div>
              <div>
                <label className="mb-1.5 block text-xs font-semibold text-ink">استان</label>
                <input value={shippingProvince} onChange={(e) => setShippingProvince(e.target.value)} className="input-field" />
              </div>
              <div>
                <label className="mb-1.5 block text-xs font-semibold text-ink">شهر</label>
                <input value={shippingCity} onChange={(e) => setShippingCity(e.target.value)} className="input-field" />
              </div>
              <div className="sm:col-span-2">
                <label className="mb-1.5 block text-xs font-semibold text-ink">نشانی کامل پستی</label>
                <textarea required rows={2} value={shippingAddress} onChange={(e) => setShippingAddress(e.target.value)} className="input-field" placeholder="خیابان، کوچه، پلاک، واحد" />
              </div>
              <div>
                <label className="mb-1.5 block text-xs font-semibold text-ink">کد پستی (اختیاری)</label>
                <input dir="ltr" value={shippingPostalCode} onChange={(e) => setShippingPostalCode(e.target.value)} className="input-field text-left tabular-nums" />
              </div>
            </div>
          </div>
        </div>

        {/* Sticky Breakdown Card */}
        <aside className="lg:col-span-4">
          <div className="card sticky top-28 p-6">
            <h3 className="text-base font-extrabold text-ink">خلاصهٔ مبلغ قابل کارت‌به‌کارت</h3>
            <p className="mt-1 text-xs text-ink-muted">
              زمان تخمینی تحویل: {formatNumberFa(config.estimatedDeliveryDaysMin)} تا {formatNumberFa(config.estimatedDeliveryDaysMax)} روز کاری
            </p>

            <div className="mt-5 space-y-3 border-t border-line pt-4 text-sm">
              {quoteLoading && (
                <div className="flex items-center gap-2 text-xs text-ink-muted">
                  <Loader2 className="h-4 w-4 animate-spin text-brand" />
                  در حال محاسبهٔ دقیق روی سرور...
                </div>
              )}

              {quoteError && (
                <div className="rounded-xl border border-red-200 bg-red-50 p-3 text-xs leading-6 text-red-700">
                  {quoteError}
                </div>
              )}

              {quote && (
                <>
                  <Row
                    label={`مبلغ کالا (${formatForeign(quote.foreignTotal, quote.currencyCode)})`}
                    value={formatToman(quote.itemsRial)}
                  />
                  <Row
                    label={`نرخ اعمال‌شده هر ${quote.currencyCode}`}
                    value={formatToman(quote.effectiveRateRial)}
                    muted
                  />
                  <Row
                    label={`کارمزد خرید و سفارش (${formatNumberFa(quote.serviceFeePercent)}٪)`}
                    value={formatToman(quote.serviceFeeRial)}
                  />
                  <Row
                    label={`برآورد حمل بین‌المللی (${formatNumberFa(quote.estimatedWeightGrams)} گرم)`}
                    value={formatToman(quote.estimatedShippingRial)}
                  />
                  <div className="border-t border-dashed border-line pt-3">
                    <div className="flex items-baseline justify-between">
                      <span className="text-sm font-bold text-ink">مبلغ نهایی واریز:</span>
                      <span className="text-xl font-black text-brand tabular-nums">
                        {formatToman(quote.totalPayableRial)}
                      </span>
                    </div>
                  </div>

                  {quote.rateIsStale && (
                    <div className="rounded-xl border border-amber-200 bg-amber-50 p-2.5 text-[11px] leading-5 text-amber-800">
                      نرخ ارز ممکن است قدیمی باشد؛ پس از ثبت، ادمین قبل از خرید مبلغ نهایی را مجدد بررسی می‌کند.
                    </div>
                  )}

                  <div className="flex items-center gap-1.5 text-[11px] text-ink-muted">
                    <Clock className="h-3.5 w-3.5" />
                    نرخ ارز به مدت {formatNumberFa(config.quoteExpiryMinutes)} دقیقه پس از ثبت قفل می‌شود.
                  </div>
                </>
              )}
            </div>

            {submitError && (
              <div className="mt-4 rounded-xl border border-red-200 bg-red-50 p-3 text-xs leading-6 text-red-700">
                {submitError}
              </div>
            )}

            <button
              type="submit"
              disabled={submitting || !quote}
              className="btn-primary mt-5 w-full py-3.5"
            >
              {submitting ? <Loader2 className="h-4 w-4 animate-spin" /> : null}
              {user ? "ثبت سفارش و دریافت شماره کارت" : "ورود و دریافت شماره کارت"}
            </button>

            <div className="mt-4 flex items-start gap-2 rounded-xl bg-surface-subtle p-3 text-[11px] leading-5 text-ink-muted">
              <ShieldCheck className="mt-0.5 h-4 w-4 shrink-0 text-emerald-700" />
              <span>
                بلافاصله پس از ثبت، شماره کارت فروشگاه نمایش داده می‌شود؛ پس از واریز، تصویر فیش را آپلود می‌کنید تا ادمین تأیید و خرید را انجام دهد.
              </span>
            </div>
          </div>
        </aside>
      </form>
    </div>
  );
}

function Row({ label, value, muted }: { label: string; value: string; muted?: boolean }) {
  return (
    <div className={`flex items-center justify-between gap-2 ${muted ? "text-xs text-ink-muted" : "text-ink"}`}>
      <span>{label}</span>
      <span className="font-semibold tabular-nums">{value}</span>
    </div>
  );
}
