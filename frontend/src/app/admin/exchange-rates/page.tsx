"use client";

import { useCallback, useEffect, useState } from "react";
import { Coins, History, RefreshCw, Save, X } from "lucide-react";
import type { ExchangeRateAdmin } from "@/lib/api-types";
import { ApiError, apiRequest } from "@/lib/client-api";
import { formatNumberFa, formatPersianDate, formatToman, rialToToman, tomanToRial } from "@/lib/money";

interface ProxySettingsApi {
  allowedCurrenciesCsv: string;
  defaultServiceFeePercent: number;
  minServiceFeeRial: number;
  estimatedShippingBaseRial: number;
  internationalShippingPerKgRial: number;
  cardToCardRoundingStepRial: number;
  quoteExpiryMinutes: number;
  enableUrlPriceDetection: boolean;
  allowedDomainsCsv?: string | null;
  estimatedDeliveryDaysMin: number;
  estimatedDeliveryDaysMax: number;
  termsAndDisclaimer?: string | null;
}

interface RateHistoryItem {
  exchangeRateHistoryId: number;
  currencyCode: string;
  marketRateRial: number;
  effectiveRateRial: number;
  spreadPercent: number;
  source: string;
  wasManualOverride: boolean;
  recordedAtUtc: string;
}

export default function AdminExchangeRatesPage() {
  const [rates, setRates] = useState<ExchangeRateAdmin[]>([]);
  const [settings, setSettings] = useState<ProxySettingsApi | null>(null);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [savingSettings, setSavingSettings] = useState(false);
  const [savingCode, setSavingCode] = useState<string | null>(null);
  const [historyCode, setHistoryCode] = useState<string | null>(null);
  const [historyItems, setHistoryItems] = useState<RateHistoryItem[]>([]);
  const [msg, setMsg] = useState<{ type: "ok" | "err"; text: string } | null>(null);

  // Editable rate forms (stored in Toman for UX clarity!)
  const [forms, setForms] = useState<
    Record<
      string,
      {
        marketRateToman: string;
        spreadPercent: string;
        roundingStepToman: string;
        manualOverrideToman: string;
        manualOverrideExpires: string;
        minSafeToman: string;
        maxSafeToman: string;
        isActive: boolean;
      }
    >
  >({});

  // Editable proxy settings form (money fields in Toman!)
  const [sForm, setSForm] = useState({
    allowedCurrenciesCsv: "TRY,USD,EUR",
    defaultServiceFeePercent: "12",
    minServiceFeeToman: "100000",
    estimatedShippingBaseToman: "150000",
    internationalShippingPerKgToman: "450000",
    cardToCardRoundingStepToman: "1000",
    quoteExpiryMinutes: "30",
    enableUrlPriceDetection: true,
    allowedDomainsCsv: "",
    estimatedDeliveryDaysMin: "14",
    estimatedDeliveryDaysMax: "25",
    termsAndDisclaimer: ""
  });

  const hydrateRateForms = (items: ExchangeRateAdmin[]) => {
    const next: typeof forms = {};
    for (const r of items) {
      next[r.currencyCode] = {
        marketRateToman: String(rialToToman(r.marketRateRial)),
        spreadPercent: String(r.spreadPercent),
        roundingStepToman: String(rialToToman(r.roundingStepRial)),
        manualOverrideToman: r.manualOverrideRateRial != null ? String(rialToToman(r.manualOverrideRateRial)) : "",
        manualOverrideExpires: r.manualOverrideExpiresAtUtc ? r.manualOverrideExpiresAtUtc.slice(0, 16) : "",
        minSafeToman: String(rialToToman(r.minSafeRateRial)),
        maxSafeToman: String(rialToToman(r.maxSafeRateRial)),
        isActive: r.isActive
      };
    }
    setForms(next);
  };

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const [r, s] = await Promise.all([
        apiRequest<ExchangeRateAdmin[]>("/api/v1/admin/exchange-rates"),
        apiRequest<ProxySettingsApi>("/api/v1/admin/proxy-orders/settings")
      ]);
      setRates(r);
      hydrateRateForms(r);
      setSettings(s);
      setSForm({
        allowedCurrenciesCsv: s.allowedCurrenciesCsv,
        defaultServiceFeePercent: String(s.defaultServiceFeePercent),
        minServiceFeeToman: String(rialToToman(s.minServiceFeeRial)),
        estimatedShippingBaseToman: String(rialToToman(s.estimatedShippingBaseRial)),
        internationalShippingPerKgToman: String(rialToToman(s.internationalShippingPerKgRial)),
        cardToCardRoundingStepToman: String(rialToToman(s.cardToCardRoundingStepRial)),
        quoteExpiryMinutes: String(s.quoteExpiryMinutes),
        enableUrlPriceDetection: s.enableUrlPriceDetection,
        allowedDomainsCsv: s.allowedDomainsCsv || "",
        estimatedDeliveryDaysMin: String(s.estimatedDeliveryDaysMin),
        estimatedDeliveryDaysMax: String(s.estimatedDeliveryDaysMax),
        termsAndDisclaimer: s.termsAndDisclaimer || ""
      });
    } catch (e) {
      setMsg({ type: "err", text: e instanceof ApiError ? e.message : "خطا در دریافت اطلاعات" });
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const handleRefreshNow = async () => {
    setRefreshing(true);
    setMsg(null);
    try {
      const res = await apiRequest<{ provider: string; updatedCount: number; warning?: string | null; rates: ExchangeRateAdmin[] }>(
        "/api/v1/admin/exchange-rates/refresh",
        { method: "POST" }
      );
      setRates(res.rates);
      hydrateRateForms(res.rates);
      setMsg({
        type: res.warning ? "err" : "ok",
        text: `منبع ${res.provider}: ${formatNumberFa(res.updatedCount)} نرخ به‌روز شد.${res.warning ? ` (${res.warning})` : ""}`
      });
    } catch (e) {
      setMsg({ type: "err", text: e instanceof ApiError ? e.message : "به‌روزرسانی ناموفق بود." });
    } finally {
      setRefreshing(false);
    }
  };

  const handleSaveRate = async (code: string) => {
    const f = forms[code];
    if (!f) return;
    setSavingCode(code);
    setMsg(null);
    try {
      const updated = await apiRequest<ExchangeRateAdmin>(`/api/v1/admin/exchange-rates/${code}`, {
        method: "PUT",
        body: JSON.stringify({
          marketRateRial: f.marketRateToman ? tomanToRial(Number(f.marketRateToman)) : null,
          spreadPercent: Number(f.spreadPercent || 0),
          roundingStepRial: Math.max(10, tomanToRial(Number(f.roundingStepToman || 100))),
          manualOverrideRateRial: f.manualOverrideToman ? tomanToRial(Number(f.manualOverrideToman)) : null,
          manualOverrideExpiresAtUtc: f.manualOverrideExpires ? new Date(f.manualOverrideExpires).toISOString() : null,
          minSafeRateRial: tomanToRial(Number(f.minSafeToman || 0)),
          maxSafeRateRial: tomanToRial(Number(f.maxSafeToman || 0)),
          isActive: f.isActive
        })
      });
      setRates((prev) => prev.map((r) => (r.currencyCode === code ? updated : r)));
      setMsg({ type: "ok", text: `نرخ ${updated.displayNameFa} ذخیره شد.` });
    } catch (e) {
      setMsg({ type: "err", text: e instanceof ApiError ? e.message : "ذخیرهٔ نرخ ناموفق بود." });
    } finally {
      setSavingCode(null);
    }
  };

  const openHistory = async (code: string) => {
    setHistoryCode(code);
    try {
      const items = await apiRequest<RateHistoryItem[]>(`/api/v1/admin/exchange-rates/${code}/history?limit=40`);
      setHistoryItems(items);
    } catch {
      setHistoryItems([]);
    }
  };

  const handleSaveSettings = async (e: React.FormEvent) => {
    e.preventDefault();
    setSavingSettings(true);
    setMsg(null);
    try {
      const updated = await apiRequest<ProxySettingsApi>("/api/v1/admin/proxy-orders/settings", {
        method: "PUT",
        body: JSON.stringify({
          allowedCurrenciesCsv: sForm.allowedCurrenciesCsv,
          defaultServiceFeePercent: Number(sForm.defaultServiceFeePercent),
          minServiceFeeRial: tomanToRial(Number(sForm.minServiceFeeToman)),
          estimatedShippingBaseRial: tomanToRial(Number(sForm.estimatedShippingBaseToman)),
          internationalShippingPerKgRial: tomanToRial(Number(sForm.internationalShippingPerKgToman)),
          cardToCardRoundingStepRial: tomanToRial(Number(sForm.cardToCardRoundingStepToman)),
          quoteExpiryMinutes: Number(sForm.quoteExpiryMinutes),
          enableUrlPriceDetection: sForm.enableUrlPriceDetection,
          allowedDomainsCsv: sForm.allowedDomainsCsv.trim() || null,
          estimatedDeliveryDaysMin: Number(sForm.estimatedDeliveryDaysMin),
          estimatedDeliveryDaysMax: Number(sForm.estimatedDeliveryDaysMax),
          termsAndDisclaimer: sForm.termsAndDisclaimer.trim() || null
        })
      });
      setSettings(updated);
      setMsg({ type: "ok", text: "قوانین کارمزد و باربری خرید از ترکیه با موفقیت ذخیره شد." });
    } catch (e) {
      setMsg({ type: "err", text: e instanceof ApiError ? e.message : "ذخیرهٔ قوانین ناموفق بود." });
    } finally {
      setSavingSettings(false);
    }
  };

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 className="text-2xl font-extrabold text-ink">نرخ ارز و قوانین خرید از ترکیه</h1>
          <p className="mt-1 text-sm text-ink-muted">
            تمامی مبالغ در این صفحه بر حسب <strong className="text-ink">تومان</strong> وارد و نمایش داده می‌شوند (بک‌اند خودکار به ریال تبدیل می‌کند).
          </p>
        </div>
        <button type="button" onClick={handleRefreshNow} disabled={refreshing} className="btn-dark py-2.5 text-xs">
          <RefreshCw className={`h-4 w-4 ${refreshing ? "animate-spin" : ""}`} />
          به‌روزرسانی فوری از منبع ارز
        </button>
      </div>

      {msg && (
        <div
          className={`rounded-xl border px-4 py-3 text-sm ${
            msg.type === "ok"
              ? "border-emerald-200 bg-emerald-50 text-emerald-800"
              : "border-red-200 bg-red-50 text-red-700"
          }`}
        >
          {msg.text}
        </div>
      )}

      {loading ? (
        <div className="card p-10 text-center text-sm text-ink-muted">در حال بارگذاری نرخ‌ها...</div>
      ) : (
        <div className="space-y-4">
          {rates.map((r) => {
            const f = forms[r.currencyCode];
            if (!f) return null;
            const updateField = (patch: Partial<typeof f>) =>
              setForms((prev) => ({ ...prev, [r.currencyCode]: { ...prev[r.currencyCode], ...patch } }));

            return (
              <div key={r.currencyCode} className="card space-y-4 p-5">
                <div className="flex flex-wrap items-center justify-between gap-3 border-b border-line pb-3">
                  <div className="flex items-center gap-3">
                    <span className="flex h-10 w-10 items-center justify-center rounded-xl bg-brand-soft text-sm font-black text-brand">
                      {r.symbol}
                    </span>
                    <div>
                      <div className="flex items-center gap-2">
                        <span className="font-extrabold text-ink">
                          {r.displayNameFa} ({r.currencyCode})
                        </span>
                        <span
                          className={`badge ${
                            r.isManualOverrideActive
                              ? "bg-amber-100 text-amber-800"
                              : r.isStale
                                ? "bg-red-50 text-red-700"
                                : "bg-emerald-50 text-emerald-700"
                          }`}
                        >
                          {r.isManualOverrideActive ? "نرخ دستی فعال" : r.isStale ? "نیاز به همگام‌سازی" : "زنده"}
                        </span>
                      </div>
                      <div className="text-xs text-ink-muted">
                        نرخ مؤثر فعلی:{" "}
                        <strong className="text-ink tabular-nums">{formatToman(r.effectiveRateRial)}</strong> · منبع: {r.source} · آخرین تغییر: {formatPersianDate(r.updatedAtUtc)}
                      </div>
                    </div>
                  </div>
                  <div className="flex items-center gap-2">
                    <button type="button" onClick={() => openHistory(r.currencyCode)} className="btn-secondary px-3 py-1.5 text-xs">
                      <History className="h-3.5 w-3.5" />
                      تاریخچه
                    </button>
                    <button
                      type="button"
                      disabled={savingCode === r.currencyCode}
                      onClick={() => handleSaveRate(r.currencyCode)}
                      className="btn-primary px-4 py-1.5 text-xs"
                    >
                      <Save className="h-3.5 w-3.5" />
                      {savingCode === r.currencyCode ? "در حال ذخیره..." : "ذخیره"}
                    </button>
                  </div>
                </div>

                {r.lastSyncError && (
                  <div className="rounded-lg bg-red-50 px-3 py-2 text-xs text-red-700">
                    آخرین خطای همگام‌سازی: {r.lastSyncError}
                  </div>
                )}

                <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
                  <div>
                    <label className="mb-1 block text-xs font-semibold text-ink-muted">نرخ پایه بازار (تومان)</label>
                    <input type="number" value={f.marketRateToman} onChange={(e) => updateField({ marketRateToman: e.target.value })} className="input-field tabular-nums" dir="ltr" />
                  </div>
                  <div>
                    <label className="mb-1 block text-xs font-semibold text-ink-muted">درصد اسپرد / حاشیه (%)</label>
                    <input type="number" step="0.1" value={f.spreadPercent} onChange={(e) => updateField({ spreadPercent: e.target.value })} className="input-field tabular-nums" dir="ltr" />
                  </div>
                  <div>
                    <label className="mb-1 block text-xs font-semibold text-ink-muted">گام گردکردن (تومان)</label>
                    <input type="number" value={f.roundingStepToman} onChange={(e) => updateField({ roundingStepToman: e.target.value })} className="input-field tabular-nums" dir="ltr" />
                  </div>
                  <div className="flex items-end pb-2">
                    <label className="flex items-center gap-2 text-xs font-semibold text-ink">
                      <input type="checkbox" checked={f.isActive} onChange={(e) => updateField({ isActive: e.target.checked })} className="h-4 w-4 accent-brand" />
                      فعال برای مشتری
                    </label>
                  </div>
                  <div>
                    <label className="mb-1 block text-xs font-semibold text-ink-muted">Override دستی (تومان، اختیاری)</label>
                    <input type="number" value={f.manualOverrideToman} onChange={(e) => updateField({ manualOverrideToman: e.target.value })} className="input-field tabular-nums" dir="ltr" placeholder="خالی = نرخ خودکار" />
                  </div>
                  <div>
                    <label className="mb-1 block text-xs font-semibold text-ink-muted">انقضای نرخ دستی</label>
                    <input type="datetime-local" value={f.manualOverrideExpires} onChange={(e) => updateField({ manualOverrideExpires: e.target.value })} className="input-field text-xs" dir="ltr" />
                  </div>
                  <div>
                    <label className="mb-1 block text-xs font-semibold text-ink-muted">کف ایمنی نرخ (تومان)</label>
                    <input type="number" value={f.minSafeToman} onChange={(e) => updateField({ minSafeToman: e.target.value })} className="input-field tabular-nums" dir="ltr" />
                  </div>
                  <div>
                    <label className="mb-1 block text-xs font-semibold text-ink-muted">سقف ایمنی نرخ (تومان)</label>
                    <input type="number" value={f.maxSafeToman} onChange={(e) => updateField({ maxSafeToman: e.target.value })} className="input-field tabular-nums" dir="ltr" />
                  </div>
                </div>
              </div>
            );
          })}
        </div>
      )}

      {/* Proxy Calculation Settings */}
      {settings && (
        <form onSubmit={handleSaveSettings} className="card space-y-5 p-6">
          <div className="flex items-center gap-2 border-b border-line pb-3">
            <Coins className="h-5 w-5 text-brand" />
            <h2 className="text-lg font-extrabold text-ink">قوانین محاسبهٔ پیش‌فاکتور خرید با لینک</h2>
          </div>

          <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            <div>
              <label className="mb-1 block text-xs font-semibold">ارزهای مجاز (با کاما)</label>
              <input value={sForm.allowedCurrenciesCsv} onChange={(e) => setSForm({ ...sForm, allowedCurrenciesCsv: e.target.value })} className="input-field" dir="ltr" />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">درصد کارمزد پیش‌فرض (%)</label>
              <input type="number" step="0.1" value={sForm.defaultServiceFeePercent} onChange={(e) => setSForm({ ...sForm, defaultServiceFeePercent: e.target.value })} className="input-field tabular-nums" dir="ltr" />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">حداقل کارمزد (تومان)</label>
              <input type="number" value={sForm.minServiceFeeToman} onChange={(e) => setSForm({ ...sForm, minServiceFeeToman: e.target.value })} className="input-field tabular-nums" dir="ltr" />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">هزینه پایهٔ باربری (تومان)</label>
              <input type="number" value={sForm.estimatedShippingBaseToman} onChange={(e) => setSForm({ ...sForm, estimatedShippingBaseToman: e.target.value })} className="input-field tabular-nums" dir="ltr" />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">باربری به ازای هر کیلوگرم (تومان)</label>
              <input type="number" value={sForm.internationalShippingPerKgToman} onChange={(e) => setSForm({ ...sForm, internationalShippingPerKgToman: e.target.value })} className="input-field tabular-nums" dir="ltr" />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">گام گردکردن مبلغ نهایی (تومان)</label>
              <input type="number" value={sForm.cardToCardRoundingStepToman} onChange={(e) => setSForm({ ...sForm, cardToCardRoundingStepToman: e.target.value })} className="input-field tabular-nums" dir="ltr" />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">مهلت اعتبار پیش‌فاکتور (دقیقه)</label>
              <input type="number" value={sForm.quoteExpiryMinutes} onChange={(e) => setSForm({ ...sForm, quoteExpiryMinutes: e.target.value })} className="input-field tabular-nums" dir="ltr" />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">حداقل روز تحویل</label>
              <input type="number" value={sForm.estimatedDeliveryDaysMin} onChange={(e) => setSForm({ ...sForm, estimatedDeliveryDaysMin: e.target.value })} className="input-field tabular-nums" dir="ltr" />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">حداکثر روز تحویل</label>
              <input type="number" value={sForm.estimatedDeliveryDaysMax} onChange={(e) => setSForm({ ...sForm, estimatedDeliveryDaysMax: e.target.value })} className="input-field tabular-nums" dir="ltr" />
            </div>
          </div>

          <div>
            <label className="mb-1 block text-xs font-semibold">دامنه‌های مجاز (خالی = همهٔ سایت‌های معتبر؛ مثال: trendyol.com,zara.com)</label>
            <input value={sForm.allowedDomainsCsv} onChange={(e) => setSForm({ ...sForm, allowedDomainsCsv: e.target.value })} className="input-field" dir="ltr" />
          </div>

          <label className="flex items-center gap-2 text-sm font-semibold text-ink">
            <input
              type="checkbox"
              checked={sForm.enableUrlPriceDetection}
              onChange={(e) => setSForm({ ...sForm, enableUrlPriceDetection: e.target.checked })}
              className="h-4 w-4 accent-brand"
            />
            تلاش خودکار برای حدس قیمت و عنوان از لینک محصول (در صورت محدودیت سایت، مشتری دستی وارد می‌کند)
          </label>

          <div>
            <label className="mb-1 block text-xs font-semibold">شرایط و توضیحات بالای فرم سفارش ترکیه</label>
            <textarea rows={3} value={sForm.termsAndDisclaimer} onChange={(e) => setSForm({ ...sForm, termsAndDisclaimer: e.target.value })} className="input-field" />
          </div>

          <button type="submit" disabled={savingSettings} className="btn-primary">
            <Save className="h-4 w-4" />
            {savingSettings ? "در حال ذخیره..." : "ذخیرهٔ قوانین خرید با لینک"}
          </button>
        </form>
      )}

      {/* History Modal */}
      {historyCode && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 p-4">
          <div className="max-h-[80vh] w-full max-w-2xl overflow-hidden rounded-2xl bg-white shadow-2xl">
            <div className="flex items-center justify-between border-b border-line px-5 py-4">
              <h3 className="font-extrabold text-ink">تاریخچهٔ نرخ {historyCode}</h3>
              <button type="button" onClick={() => setHistoryCode(null)} className="rounded-lg p-1 hover:bg-surface-subtle">
                <X className="h-5 w-5" />
              </button>
            </div>
            <div className="max-h-[60vh] overflow-y-auto p-4">
              {historyItems.length === 0 ? (
                <div className="py-8 text-center text-sm text-ink-muted">سابقه‌ای ثبت نشده است.</div>
              ) : (
                <table className="w-full text-right text-xs tabular-nums">
                  <thead className="border-b border-line text-ink-muted">
                    <tr>
                      <th className="py-2">زمان</th>
                      <th className="py-2">بازار</th>
                      <th className="py-2">مؤثر</th>
                      <th className="py-2">منبع</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-line">
                    {historyItems.map((h) => (
                      <tr key={h.exchangeRateHistoryId}>
                        <td className="py-2">{formatPersianDate(h.recordedAtUtc)}</td>
                        <td className="py-2">{formatToman(h.marketRateRial)}</td>
                        <td className="py-2 font-bold">{formatToman(h.effectiveRateRial)}</td>
                        <td className="py-2">
                          {h.wasManualOverride ? "دستی" : h.source}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
