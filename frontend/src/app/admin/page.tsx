"use client";

import Link from "next/link";
import { useCallback, useEffect, useState } from "react";
import {
  AlertTriangle,
  ArrowLeft,
  Coins,
  Globe,
  Package,
  RefreshCw,
  Settings,
  ShoppingBag,
  Sparkles,
  TrendingUp
} from "lucide-react";
import type { ExchangeRateAdmin, PagedResult, ProxyOrder } from "@/lib/api-types";
import { ApiError, apiRequest } from "@/lib/client-api";
import { formatNumberFa, formatPersianDate, formatToman } from "@/lib/money";
import { useApp } from "@/components/AppProvider";

interface AdminAnalyticsOverview {
  totalOrders: number;
  paidOrders: number;
  pendingOrders: number;
  shippedOrders: number;
  deliveredOrders: number;
  grossSalesRial: number;
  netRevenueRial: number;
  averageOrderValueRial: number;
  newCustomersCount: number;
  activeProductsCount: number;
  lowStockCount: number;
  pendingOperations: {
    pendingReturnRequests: number;
    pendingProductReviews: number;
    pendingProductQuestions: number;
    pendingSellerKyc: number;
    pendingPayouts: number;
    failedOutboxMessages: number;
  };
}

export default function AdminDashboardPage() {
  const { settings } = useApp();
  const [overview, setOverview] = useState<AdminAnalyticsOverview | null>(null);
  const [pendingReceipts, setPendingReceipts] = useState<number>(0);
  const [rates, setRates] = useState<ExchangeRateAdmin[]>([]);
  const [loading, setLoading] = useState(true);
  const [refreshingRates, setRefreshingRates] = useState(false);
  const [presetLoading, setPresetLoading] = useState(false);
  const [message, setMessage] = useState<{ type: "ok" | "err"; text: string } | null>(null);

  const loadData = useCallback(async () => {
    setLoading(true);
    try {
      const [ov, proxyPending, adminRates] = await Promise.allSettled([
        apiRequest<AdminAnalyticsOverview>("/api/v1/admin/analytics/overview"),
        apiRequest<PagedResult<ProxyOrder>>("/api/v1/admin/proxy-orders?status=ReceiptSubmitted&pageSize=1"),
        apiRequest<ExchangeRateAdmin[]>("/api/v1/admin/exchange-rates")
      ]);
      if (ov.status === "fulfilled") setOverview(ov.value);
      if (proxyPending.status === "fulfilled") setPendingReceipts(proxyPending.value.totalCount);
      if (adminRates.status === "fulfilled") setRates(adminRates.value);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void loadData();
  }, [loadData]);

  const handleRefreshRates = async () => {
    setRefreshingRates(true);
    setMessage(null);
    try {
      const res = await apiRequest<{ updatedCount: number; warning?: string | null; rates: ExchangeRateAdmin[] }>(
        "/api/v1/admin/exchange-rates/refresh",
        { method: "POST" }
      );
      setRates(res.rates);
      setMessage({
        type: res.warning ? "err" : "ok",
        text: res.warning
          ? `به‌روزرسانی انجام شد (${formatNumberFa(res.updatedCount)} ارز) — هشدار: ${res.warning}`
          : `نرخ ${formatNumberFa(res.updatedCount)} ارز با موفقیت به‌روزرسانی شد.`
      });
    } catch (e) {
      setMessage({ type: "err", text: e instanceof ApiError ? e.message : "خطا در به‌روزرسانی نرخ ارز" });
    } finally {
      setRefreshingRates(false);
    }
  };

  const handleApplyClothingPreset = async () => {
    if (!window.confirm("پریست تخصصی پوشاک و کفش (دسته‌بندی‌ها و ویژگی‌های سایز/رنگ/جنس) اعمال شود؟")) return;
    setPresetLoading(true);
    setMessage(null);
    try {
      await apiRequest("/api/v1/admin/catalog/apply-preset/clothing", { method: "POST" });
      setMessage({ type: "ok", text: "پریست پوشاک و کفش با موفقیت اعمال شد." });
    } catch (e) {
      setMessage({ type: "err", text: e instanceof ApiError ? e.message : "اعمال پریست ناموفق بود." });
    } finally {
      setPresetLoading(false);
    }
  };

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <h1 className="text-2xl font-extrabold text-ink">داشبورد مدیریت</h1>
          <p className="mt-1 text-sm text-ink-muted">
            خلاصهٔ فروش، فیش‌های خرید از ترکیه در انتظار بررسی و وضعیت نرخ‌های ارز.
          </p>
        </div>
        <div className="flex flex-wrap gap-2">
          <button type="button" onClick={handleRefreshRates} disabled={refreshingRates} className="btn-secondary py-2.5 text-xs">
            <RefreshCw className={`h-4 w-4 ${refreshingRates ? "animate-spin" : ""}`} />
            به‌روزرسانی نرخ ارز
          </button>
          <button type="button" onClick={handleApplyClothingPreset} disabled={presetLoading} className="btn-dark py-2.5 text-xs">
            <Sparkles className="h-4 w-4" />
            {presetLoading ? "در حال اعمال..." : "اعمال پریست پوشاک"}
          </button>
        </div>
      </div>

      {message && (
        <div
          className={`rounded-xl border px-4 py-3 text-sm ${
            message.type === "ok"
              ? "border-emerald-200 bg-emerald-50 text-emerald-800"
              : "border-red-200 bg-red-50 text-red-700"
          }`}
        >
          {message.text}
        </div>
      )}

      {/* Setup Warnings */}
      {(!settings.enableProxyOrders || !settings.bankTransferInstructions) && (
        <div className="rounded-2xl border border-amber-200 bg-amber-50 p-4 text-sm text-amber-900">
          <div className="mb-1 flex items-center gap-2 font-bold">
            <AlertTriangle className="h-4 w-4" />
            چک‌لیست راه‌اندازی خرید با لینک از ترکیه
          </div>
          <ul className="mr-5 list-disc space-y-1 text-xs leading-6">
            {!settings.enableProxyOrders && (
              <li>
                ماژول خرید با لینک در حال حاضر غیرفعال است — از بخش{" "}
                <Link href="/admin/settings" className="font-bold underline">تنظیمات و کارت‌به‌کارت</Link>{" "}
                آن را فعال کنید.
              </li>
            )}
            {!settings.bankTransferInstructions && (
              <li>
                متن شماره کارت / شبا برای واریز مشتری تنظیم نشده — در{" "}
                <Link href="/admin/settings" className="font-bold underline">تنظیمات و کارت‌به‌کارت</Link>{" "}
                وارد کنید.
              </li>
            )}
          </ul>
        </div>
      )}

      {/* KPI Cards */}
      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <KpiCard
          label="فیش‌های ترکیه منتظر تأیید"
          value={formatNumberFa(pendingReceipts)}
          accent={pendingReceipts > 0 ? "text-brand" : "text-ink"}
          icon={Globe}
          href="/admin/proxy-orders?status=ReceiptSubmitted"
        />
        <KpiCard
          label="درآمد خالص فروشگاه"
          value={loading ? "..." : formatToman(overview?.netRevenueRial ?? 0)}
          icon={TrendingUp}
          href="/admin/orders"
        />
        <KpiCard
          label="سفارش‌های در انتظار"
          value={loading ? "..." : formatNumberFa(overview?.pendingOrders ?? 0)}
          icon={ShoppingBag}
          href="/admin/orders"
        />
        <KpiCard
          label="کالاهای فعال / رو به اتمام"
          value={loading ? "..." : `${formatNumberFa(overview?.activeProductsCount ?? 0)} / ${formatNumberFa(overview?.lowStockCount ?? 0)}`}
          icon={Package}
          href="/admin/catalog"
        />
      </div>

      {/* Live FX Snapshot */}
      <div className="card p-6">
        <div className="mb-4 flex items-center justify-between">
          <h2 className="flex items-center gap-2 text-base font-extrabold text-ink">
            <Coins className="h-5 w-5 text-brand" />
            وضعیت نرخ‌های ارز مؤثر (تومان)
          </h2>
          <Link href="/admin/exchange-rates" className="inline-flex items-center gap-1 text-xs font-bold text-brand hover:underline">
            مدیریت کامل و قوانین
            <ArrowLeft className="h-3.5 w-3.5" />
          </Link>
        </div>
        {rates.length === 0 ? (
          <div className="text-sm text-ink-muted">هنوز نرخی دریافت نشده است.</div>
        ) : (
          <div className="grid gap-3 sm:grid-cols-3">
            {rates.map((r) => (
              <div key={r.currencyCode} className="rounded-xl border border-line bg-surface p-4">
                <div className="flex items-center justify-between">
                  <span className="text-sm font-bold text-ink">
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
                    {r.isManualOverrideActive ? "نرخ دستی" : r.isStale ? "قدیمی" : "زنده"}
                  </span>
                </div>
                <div className="mt-2 text-xl font-black text-ink tabular-nums">
                  {formatToman(r.effectiveRateRial)}
                </div>
                <div className="mt-1 text-[11px] text-ink-faint">
                  بازار: {formatToman(r.marketRateRial)} · اسپرد: {formatNumberFa(r.spreadPercent)}%
                </div>
                <div className="mt-1 text-[11px] text-ink-faint">
                  به‌روزرسانی: {formatPersianDate(r.updatedAtUtc)}
                </div>
              </div>
            ))}
          </div>
        )}
      </div>

      {/* Quick Actions */}
      <div className="grid gap-4 md:grid-cols-3">
        <QuickLink
          href="/admin/proxy-orders"
          title="بررسی فیش و خرید از ترکیه"
          desc="مشاهدهٔ فیش‌های خصوصی، تأیید واریز، اصلاح قیمت، ثبت کد رهگیری و بازگشت وجه."
          icon={Globe}
        />
        <QuickLink
          href="/admin/exchange-rates"
          title="تنظیم کارمزد و باربری"
          desc="درصد کارمزد، حداقل کارمزد، هزینهٔ پایه و هر کیلوگرم باربری ترکیه به ایران."
          icon={Coins}
        />
        <QuickLink
          href="/admin/settings"
          title="شماره کارت و برندینگ"
          desc="ویرایش نام و رنگ فروشگاه، فعال‌سازی خرید لینکی و متن راهنمای کارت‌به‌کارت."
          icon={Settings}
        />
      </div>
    </div>
  );
}

function KpiCard({
  label,
  value,
  icon: Icon,
  href,
  accent = "text-ink"
}: {
  label: string;
  value: string;
  icon: React.ComponentType<{ className?: string }>;
  href: string;
  accent?: string;
}) {
  return (
    <Link href={href} className="card block p-5 transition hover:border-brand/40">
      <div className="flex items-center justify-between text-ink-muted">
        <span className="text-xs font-semibold">{label}</span>
        <Icon className="h-4 w-4 text-brand" />
      </div>
      <div className={`mt-3 text-xl font-black tabular-nums ${accent}`}>{value}</div>
    </Link>
  );
}

function QuickLink({
  href,
  title,
  desc,
  icon: Icon
}: {
  href: string;
  title: string;
  desc: string;
  icon: React.ComponentType<{ className?: string }>;
}) {
  return (
    <Link href={href} className="card block p-5 transition hover:border-brand/40">
      <div className="mb-3 flex h-10 w-10 items-center justify-center rounded-xl bg-brand-soft text-brand">
        <Icon className="h-5 w-5" />
      </div>
      <div className="text-sm font-extrabold text-ink">{title}</div>
      <p className="mt-1 text-xs leading-6 text-ink-muted">{desc}</p>
    </Link>
  );
}
