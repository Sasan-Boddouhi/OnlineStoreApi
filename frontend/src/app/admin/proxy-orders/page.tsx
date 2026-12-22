"use client";

import { useSearchParams } from "next/navigation";
import { Suspense, useCallback, useEffect, useState } from "react";
import {
  CheckCircle2,
  ExternalLink,
  RefreshCw,
  Search,
  SlidersHorizontal,
  Truck,
  Undo2,
  X,
  XCircle
} from "lucide-react";
import type { PagedResult, ProxyOrder } from "@/lib/api-types";
import { ApiError, apiRequest, getReceiptPreviewUrl } from "@/lib/client-api";
import {
  PROXY_STATUS_META,
  formatForeign,
  formatNumberFa,
  formatPersianDate,
  formatToman,
  rialToToman,
  tomanToRial
} from "@/lib/money";

const STATUS_FILTERS = [
  { key: "", label: "همه" },
  { key: "ReceiptSubmitted", label: "فیش در انتظار تأیید" },
  { key: "AdjustmentRequired", label: "نیاز به اصلاح" },
  { key: "AwaitingPayment", label: "در انتظار واریز" },
  { key: "PaymentConfirmed", label: "واریز تأیید شده" },
  { key: "Purchasing", label: "در حال خرید" },
  { key: "PurchasedFromSource", label: "خریداری شد" },
  { key: "InTransitToIran", label: "در مسیر ایران" },
  { key: "ArrivedInIran", label: "انبار ایران" },
  { key: "ShippedDomestic", label: "ارسال داخلی" },
  { key: "Delivered", label: "تحویل شده" },
  { key: "Rejected", label: "رد شده" },
  { key: "Refunded", label: "برگشت وجه" }
];

const WORKFLOW_STATUSES = [
  "PaymentConfirmed",
  "Purchasing",
  "PurchasedFromSource",
  "InTransitToIran",
  "ArrivedInIran",
  "ShippedDomestic",
  "Delivered",
  "Cancelled"
];

function AdminProxyOrdersInner() {
  const searchParams = useSearchParams();
  const [statusFilter, setStatusFilter] = useState(searchParams.get("status") || "");
  const [search, setSearch] = useState("");
  const [page, setPage] = useState(1);
  const [data, setData] = useState<PagedResult<ProxyOrder> | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [selected, setSelected] = useState<ProxyOrder | null>(null);

  const loadOrders = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const qs = new URLSearchParams({
        pageNumber: String(page),
        pageSize: "20"
      });
      if (statusFilter) qs.set("status", statusFilter);
      if (search.trim()) qs.set("search", search.trim());
      const res = await apiRequest<PagedResult<ProxyOrder>>(`/api/v1/admin/proxy-orders?${qs.toString()}`);
      setData(res);
    } catch (e) {
      setError(e instanceof ApiError ? e.message : "خطا در دریافت سفارش‌های ترکیه");
    } finally {
      setLoading(false);
    }
  }, [page, search, statusFilter]);

  useEffect(() => {
    void loadOrders();
  }, [loadOrders]);

  const handleUpdated = (updated: ProxyOrder) => {
    setSelected(updated);
    setData((prev) =>
      prev
        ? {
            ...prev,
            items: prev.items.map((o) => (o.proxyOrderId === updated.proxyOrderId ? updated : o))
          }
        : prev
    );
  };

  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 className="text-2xl font-extrabold text-ink">مدیریت سفارش‌های خرید از ترکیه</h1>
          <p className="mt-1 text-sm text-ink-muted">
            بررسی فیش‌های کارت‌به‌کارت، تأیید واریز، اصلاح قیمت، خرید دستی از لینک و ثبت کدهای رهگیری.
          </p>
        </div>
        <button type="button" onClick={loadOrders} className="btn-secondary py-2 text-xs">
          <RefreshCw className={`h-4 w-4 ${loading ? "animate-spin" : ""}`} />
          تازه‌سازی
        </button>
      </div>

      {/* Filters */}
      <div className="card space-y-3 p-4">
        <div className="flex flex-wrap items-center gap-2">
          <div className="relative min-w-[220px] flex-1">
            <Search className="pointer-events-none absolute right-3 top-1/2 h-4 w-4 -translate-y-1/2 text-ink-faint" />
            <input
              value={search}
              onChange={(e) => {
                setSearch(e.target.value);
                setPage(1);
              }}
              placeholder="جست‌وجو بر اساس شماره سفارش، دامنه، موبایل یا کد رهگیری فیش..."
              className="input-field pr-9"
            />
          </div>
        </div>
        <div className="flex flex-wrap gap-1.5">
          {STATUS_FILTERS.map((f) => (
            <button
              key={f.key || "all"}
              type="button"
              onClick={() => {
                setStatusFilter(f.key);
                setPage(1);
              }}
              className={`rounded-full px-3 py-1.5 text-xs font-semibold transition ${
                statusFilter === f.key
                  ? "bg-brand text-white"
                  : "border border-line bg-white text-ink-muted hover:text-ink"
              }`}
            >
              {f.label}
            </button>
          ))}
        </div>
      </div>

      {error && (
        <div className="rounded-xl border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-700">
          {error}
        </div>
      )}

      {/* List */}
      <div className="card overflow-hidden">
        {loading && !data ? (
          <div className="p-10 text-center text-sm text-ink-muted">در حال دریافت فهرست...</div>
        ) : !data || data.items.length === 0 ? (
          <div className="p-10 text-center text-sm text-ink-muted">سفارشی با این فیلتر پیدا نشد.</div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[780px] text-right text-sm">
              <thead className="border-b border-line bg-surface-subtle text-xs text-ink-muted">
                <tr>
                  <th className="px-4 py-3 font-semibold">سفارش / مشتری</th>
                  <th className="px-4 py-3 font-semibold">فروشگاه / مبلغ ارزی</th>
                  <th className="px-4 py-3 font-semibold">قابل پرداخت (تومان)</th>
                  <th className="px-4 py-3 font-semibold">وضعیت</th>
                  <th className="px-4 py-3 font-semibold">تاریخ</th>
                  <th className="px-4 py-3 font-semibold">عملیات</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-line">
                {data.items.map((o) => {
                  const meta = PROXY_STATUS_META[o.status] || { label: o.status, color: "bg-stone-100 text-stone-700" };
                  return (
                    <tr key={o.proxyOrderId} className="hover:bg-surface/60">
                      <td className="px-4 py-3">
                        <div className="font-bold text-ink tabular-nums">{o.orderNumber}</div>
                        <div className="text-xs text-ink-muted">
                          {o.shippingFullName} · {o.shippingPhoneNumber}
                        </div>
                      </td>
                      <td className="px-4 py-3">
                        <div className="max-w-[200px] truncate text-xs font-semibold text-ink">
                          {o.productTitle || o.storeDomain}
                        </div>
                        <div className="text-xs text-ink-muted tabular-nums">
                          {formatForeign(o.unitForeignPrice * o.quantity, o.currencyCode)} ({formatNumberFa(o.quantity)} عدد)
                        </div>
                      </td>
                      <td className="px-4 py-3 tabular-nums">
                        <div className="font-bold text-ink">{formatToman(o.effectivePayableRial)}</div>
                        {o.paidAmountRial > 0 && (
                          <div className="text-[11px] text-emerald-700">
                            واریز: {formatToman(o.paidAmountRial)}
                          </div>
                        )}
                      </td>
                      <td className="px-4 py-3">
                        <span className={`badge ${meta.color}`}>{meta.label}</span>
                      </td>
                      <td className="px-4 py-3 text-xs text-ink-muted">
                        {formatPersianDate(o.createdAtUtc)}
                      </td>
                      <td className="px-4 py-3">
                        <button
                          type="button"
                          onClick={() => setSelected(o)}
                          className="btn-secondary px-3 py-1.5 text-xs"
                        >
                          بررسی و مدیریت
                        </button>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}

        {data && data.totalPages > 1 && (
          <div className="flex items-center justify-between border-t border-line px-4 py-3 text-xs">
            <span className="text-ink-muted">
              صفحه {formatNumberFa(data.pageNumber)} از {formatNumberFa(data.totalPages)} ({formatNumberFa(data.totalCount)} مورد)
            </span>
            <div className="flex gap-2">
              <button
                type="button"
                disabled={!data.hasPrevious}
                onClick={() => setPage((p) => p - 1)}
                className="btn-secondary px-3 py-1.5 text-xs"
              >
                قبلی
              </button>
              <button
                type="button"
                disabled={!data.hasNext}
                onClick={() => setPage((p) => p + 1)}
                className="btn-secondary px-3 py-1.5 text-xs"
              >
                بعدی
              </button>
            </div>
          </div>
        )}
      </div>

      {selected && (
        <ProxyOrderDetailModal
          order={selected}
          onClose={() => setSelected(null)}
          onUpdated={handleUpdated}
        />
      )}
    </div>
  );
}

function ProxyOrderDetailModal({
  order,
  onClose,
  onUpdated
}: {
  order: ProxyOrder;
  onClose: () => void;
  onUpdated: (order: ProxyOrder) => void;
}) {
  const [tab, setTab] = useState<"payment" | "adjust" | "status" | "refund">("payment");
  const [busy, setBusy] = useState(false);
  const [feedback, setFeedback] = useState<{ type: "ok" | "err"; text: string } | null>(null);

  // Payment
  const [receivedToman, setReceivedToman] = useState(String(rialToToman(order.effectivePayableRial)));
  const [payNote, setPayNote] = useState("");
  const [rejectReason, setRejectReason] = useState("");

  // Adjust quote
  const [adjUnitPrice, setAdjUnitPrice] = useState(String(order.unitForeignPrice));
  const [adjRateToman, setAdjRateToman] = useState(String(rialToToman(order.lockedRateRial)));
  const [adjShippingToman, setAdjShippingToman] = useState(String(rialToToman(order.estimatedShippingRial)));
  const [adjFeeToman, setAdjFeeToman] = useState(String(rialToToman(order.serviceFeeRial)));
  const [adjReason, setAdjReason] = useState("");
  const [creditOverpayment, setCreditOverpayment] = useState(true);

  // Status
  const [nextStatus, setNextStatus] = useState(
    order.status === "PaymentConfirmed" ? "Purchasing" : WORKFLOW_STATUSES.includes(order.status) ? order.status : "PaymentConfirmed"
  );
  const [sourceRef, setSourceRef] = useState(order.sourceOrderReference || "");
  const [actualCost, setActualCost] = useState(order.actualForeignCost != null ? String(order.actualForeignCost) : "");
  const [intlTrack, setIntlTrack] = useState(order.internationalTrackingCode || "");
  const [domesticCarrier, setDomesticCarrier] = useState(order.domesticCarrier || "");
  const [domesticTrack, setDomesticTrack] = useState(order.domesticTrackingCode || "");
  const [statusNote, setStatusNote] = useState("");

  // Refund
  const netPaidRial = Math.max(0, order.paidAmountRial - order.refundedAmountRial);
  const [refundToman, setRefundToman] = useState(netPaidRial > 0 ? String(rialToToman(netPaidRial)) : "");
  const [refundToWallet, setRefundToWallet] = useState(true);
  const [bankRef, setBankRef] = useState("");
  const [refundReason, setRefundReason] = useState("");

  useEffect(() => {
    setReceivedToman(String(rialToToman(order.remainingDueRial > 0 ? order.remainingDueRial : order.effectivePayableRial)));
    setAdjUnitPrice(String(order.unitForeignPrice));
    setAdjRateToman(String(rialToToman(order.lockedRateRial)));
    setAdjShippingToman(String(rialToToman(order.estimatedShippingRial)));
    setAdjFeeToman(String(rialToToman(order.serviceFeeRial)));
    const np = Math.max(0, order.paidAmountRial - order.refundedAmountRial);
    setRefundToman(np > 0 ? String(rialToToman(np)) : "");
  }, [order]);

  const runAction = async (fn: () => Promise<ProxyOrder>, okMsg: string) => {
    setBusy(true);
    setFeedback(null);
    try {
      const updated = await fn();
      onUpdated(updated);
      setFeedback({ type: "ok", text: okMsg });
    } catch (e) {
      setFeedback({ type: "err", text: e instanceof ApiError ? e.message : "عملیات انجام نشد." });
    } finally {
      setBusy(false);
    }
  };

  const receiptUrl = getReceiptPreviewUrl(order.bankTransferReceiptUrl);
  const meta = PROXY_STATUS_META[order.status] || { label: order.status, color: "bg-stone-100 text-stone-700" };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 p-4">
      <div className="flex max-h-[92vh] w-full max-w-4xl flex-col overflow-hidden rounded-2xl bg-surface shadow-2xl">
        {/* Header */}
        <div className="flex items-center justify-between border-b border-line bg-white px-5 py-4">
          <div className="flex flex-wrap items-center gap-3">
            <h2 className="text-lg font-extrabold text-ink tabular-nums">سفارش {order.orderNumber}</h2>
            <span className={`badge ${meta.color}`}>{meta.label}</span>
          </div>
          <button type="button" onClick={onClose} className="rounded-lg p-1.5 hover:bg-surface-subtle">
            <X className="h-5 w-5" />
          </button>
        </div>

        {/* Scrollable body */}
        <div className="flex-1 space-y-5 overflow-y-auto p-5">
          {feedback && (
            <div
              className={`rounded-xl border px-4 py-3 text-sm ${
                feedback.type === "ok"
                  ? "border-emerald-200 bg-emerald-50 text-emerald-800"
                  : "border-red-200 bg-red-50 text-red-700"
              }`}
            >
              {feedback.text}
            </div>
          )}

          {/* Product + Financial summary */}
          <div className="grid gap-4 md:grid-cols-2">
            <div className="card space-y-2 p-4 text-sm">
              <div className="font-bold text-ink">اطلاعات کالا و ارسال</div>
              <div className="text-xs text-ink-muted">{order.productTitle || "بدون عنوان"}</div>
              <a
                href={order.productUrl}
                target="_blank"
                rel="noopener noreferrer"
                className="inline-flex items-center gap-1 break-all text-xs font-bold text-brand hover:underline"
              >
                <ExternalLink className="h-3.5 w-3.5 shrink-0" />
                باز کردن لینک مبدأ ({order.storeDomain})
              </a>
              <div className="flex flex-wrap gap-2 pt-1 text-xs text-ink-muted">
                <span>تعداد: {formatNumberFa(order.quantity)}</span>
                <span>· وزن تخمینی: {formatNumberFa(order.estimatedWeightGrams)} گرم</span>
                {order.selectedSize && <span>· سایز: {order.selectedSize}</span>}
                {order.selectedColor && <span>· رنگ: {order.selectedColor}</span>}
              </div>
              {order.customerNotes && (
                <div className="rounded-lg bg-surface-subtle p-2 text-xs text-ink">
                  یادداشت مشتری: {order.customerNotes}
                </div>
              )}
              <div className="border-t border-line pt-2 text-xs leading-6 text-ink-muted">
                <div>
                  <strong className="text-ink">{order.shippingFullName}</strong> · {order.shippingPhoneNumber}
                </div>
                <div>
                  {order.shippingProvince} {order.shippingCity} — {order.shippingAddress}
                </div>
                {order.shippingPostalCode && <div>کد پستی: {order.shippingPostalCode}</div>}
              </div>
            </div>

            <div className="card space-y-1.5 p-4 text-xs tabular-nums">
              <div className="mb-1 text-sm font-bold text-ink">خلاصهٔ مالی (تومان)</div>
              <Row label="قیمت ارزی" value={`${formatForeign(order.unitForeignPrice, order.currencyCode)} × ${formatNumberFa(order.quantity)}`} />
              <Row label="نرخ قفل‌شده" value={formatToman(order.lockedRateRial)} />
              <Row label="معادل کالا" value={formatToman(order.itemsRial)} />
              <Row label="کارمزد خرید" value={formatToman(order.serviceFeeRial)} />
              <Row label="باربری تخمینی" value={formatToman(order.estimatedShippingRial)} />
              <div className="my-1 border-t border-line pt-1.5">
                <Row label="قابل پرداخت مؤثر" value={formatToman(order.effectivePayableRial)} bold />
                <Row label="مبلغ واریز‌شده" value={formatToman(order.paidAmountRial)} accent="text-emerald-700" />
                <Row label="برگشت‌داده‌شده" value={formatToman(order.refundedAmountRial)} accent="text-rose-700" />
                <Row label="ماندهٔ قابل پرداخت" value={formatToman(order.remainingDueRial)} bold accent={order.remainingDueRial > 0 ? "text-brand" : "text-emerald-700"} />
              </div>
              {order.adjustmentReason && (
                <div className="mt-2 rounded-lg bg-orange-50 p-2 text-[11px] text-orange-800">
                  علت اصلاح: {order.adjustmentReason}
                </div>
              )}
            </div>
          </div>

          {/* Receipt Preview */}
          <div className="card p-4">
            <div className="mb-2 flex flex-wrap items-center justify-between gap-2">
              <span className="text-sm font-bold text-ink">فیش واریز کارت‌به‌کارت</span>
              <span className="text-xs text-ink-muted">
                کد پیگیری: <strong className="text-ink">{order.bankTransferReceiptReference || "ثبت نشده"}</strong>
              </span>
            </div>
            {receiptUrl ? (
              <div className="flex flex-col items-start gap-3 sm:flex-row">
                <a href={receiptUrl} target="_blank" rel="noopener noreferrer" className="block overflow-hidden rounded-xl border border-line bg-white">
                  <img src={receiptUrl} alt="تصویر فیش واریز" className="max-h-56 w-auto object-contain" />
                </a>
                <div className="text-xs text-ink-muted">
                  زمان ارسال فیش: {formatPersianDate(order.receiptSubmittedAtUtc)}
                  <br />
                  زمان تأیید واریز: {formatPersianDate(order.paymentConfirmedAtUtc)}
                  <br />
                  <a href={receiptUrl} target="_blank" rel="noopener noreferrer" className="mt-2 inline-flex items-center gap-1 font-bold text-brand hover:underline">
                    باز کردن در اندازه کامل <ExternalLink className="h-3.5 w-3.5" />
                  </a>
                </div>
              </div>
            ) : (
              <div className="text-xs text-ink-muted">تصویر فیش آپلود نشده است.</div>
            )}
          </div>

          {/* Action Tabs */}
          <div className="card p-4">
            <div className="mb-4 flex flex-wrap gap-2 border-b border-line pb-3">
              <TabBtn active={tab === "payment"} onClick={() => setTab("payment")} icon={CheckCircle2} label="تأیید / رد فیش" />
              <TabBtn active={tab === "adjust"} onClick={() => setTab("adjust")} icon={SlidersHorizontal} label="اصلاح قیمت" />
              <TabBtn active={tab === "status"} onClick={() => setTab("status")} icon={Truck} label="وضعیت و رهگیری" />
              <TabBtn active={tab === "refund"} onClick={() => setTab("refund")} icon={Undo2} label="بازگشت وجه" />
            </div>

            {tab === "payment" && (
              <div className="grid gap-4 md:grid-cols-2">
                <div className="space-y-3 rounded-xl border border-emerald-200 bg-emerald-50/50 p-4">
                  <div className="text-sm font-bold text-emerald-900">تأیید دریافت وجه</div>
                  <div>
                    <label className="mb-1 block text-xs font-semibold text-ink">مبلغ دریافتی (تومان)</label>
                    <input
                      type="number"
                      min="0"
                      value={receivedToman}
                      onChange={(e) => setReceivedToman(e.target.value)}
                      className="input-field tabular-nums"
                    />
                  </div>
                  <div>
                    <label className="mb-1 block text-xs font-semibold text-ink">یادداشت ادمین</label>
                    <input value={payNote} onChange={(e) => setPayNote(e.target.value)} className="input-field" placeholder="مثلاً: در حساب بلو تأیید شد" />
                  </div>
                  <button
                    type="button"
                    disabled={busy}
                    onClick={() =>
                      runAction(
                        () =>
                          apiRequest<ProxyOrder>(`/api/v1/admin/proxy-orders/${order.proxyOrderId}/confirm-payment`, {
                            method: "POST",
                            body: JSON.stringify({
                              receivedAmountRial: receivedToman ? tomanToRial(Number(receivedToman)) : null,
                              adminNote: payNote || null
                            })
                          }),
                        "واریز تأیید شد. حالا می‌توانید سفارش را از لینک مبدأ خریداری کنید."
                      )
                    }
                    className="btn-primary w-full bg-emerald-700"
                  >
                    <CheckCircle2 className="h-4 w-4" />
                    تأیید واریز
                  </button>
                </div>

                <div className="space-y-3 rounded-xl border border-red-200 bg-red-50/40 p-4">
                  <div className="text-sm font-bold text-red-800">رد فیش واریز</div>
                  <div>
                    <label className="mb-1 block text-xs font-semibold text-ink">علت رد فیش (الزامی)</label>
                    <textarea
                      rows={3}
                      value={rejectReason}
                      onChange={(e) => setRejectReason(e.target.value)}
                      className="input-field"
                      placeholder="مثلاً: مبلغ واریزی مغایرت دارد / تصویر ناخوانا است."
                    />
                  </div>
                  <button
                    type="button"
                    disabled={busy || !rejectReason.trim()}
                    onClick={() =>
                      runAction(
                        () =>
                          apiRequest<ProxyOrder>(`/api/v1/admin/proxy-orders/${order.proxyOrderId}/reject-receipt`, {
                            method: "POST",
                            body: JSON.stringify({ reason: rejectReason.trim() })
                          }),
                        "فیش رد شد و دلیل آن برای مشتری ثبت گردید."
                      )
                    }
                    className="inline-flex w-full items-center justify-center gap-2 rounded-xl bg-red-600 px-5 py-3 text-sm font-semibold text-white transition hover:bg-red-700 disabled:opacity-50"
                  >
                    <XCircle className="h-4 w-4" />
                    رد فیش
                  </button>
                </div>
              </div>
            )}

            {tab === "adjust" && (
              <div className="space-y-3">
                <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
                  <div>
                    <label className="mb-1 block text-xs font-semibold">قیمت واحد ({order.currencyCode})</label>
                    <input type="number" step="0.01" value={adjUnitPrice} onChange={(e) => setAdjUnitPrice(e.target.value)} className="input-field tabular-nums" dir="ltr" />
                  </div>
                  <div>
                    <label className="mb-1 block text-xs font-semibold">نرخ ارز (تومان)</label>
                    <input type="number" value={adjRateToman} onChange={(e) => setAdjRateToman(e.target.value)} className="input-field tabular-nums" dir="ltr" />
                  </div>
                  <div>
                    <label className="mb-1 block text-xs font-semibold">باربری (تومان)</label>
                    <input type="number" value={adjShippingToman} onChange={(e) => setAdjShippingToman(e.target.value)} className="input-field tabular-nums" dir="ltr" />
                  </div>
                  <div>
                    <label className="mb-1 block text-xs font-semibold">کارمزد (تومان)</label>
                    <input type="number" value={adjFeeToman} onChange={(e) => setAdjFeeToman(e.target.value)} className="input-field tabular-nums" dir="ltr" />
                  </div>
                </div>
                <div>
                  <label className="mb-1 block text-xs font-semibold">دلیل اصلاح قیمت (الزامی)</label>
                  <input value={adjReason} onChange={(e) => setAdjReason(e.target.value)} className="input-field" placeholder="مثلاً: تغییر قیمت در سایت ترندیول یا کاهش وزن بسته" />
                </div>
                <label className="flex items-center gap-2 text-xs font-semibold text-ink">
                  <input type="checkbox" checked={creditOverpayment} onChange={(e) => setCreditOverpayment(e.target.checked)} className="h-4 w-4 rounded accent-brand" />
                  در صورت اضافه‌پرداخت مشتری، مابه‌التفاوت خودکار به کیف پول مشتری برگردانده شود.
                </label>
                <button
                  type="button"
                  disabled={busy || !adjReason.trim()}
                  onClick={() =>
                    runAction(
                      () =>
                        apiRequest<ProxyOrder>(`/api/v1/admin/proxy-orders/${order.proxyOrderId}/adjust-quote`, {
                          method: "POST",
                          body: JSON.stringify({
                            unitForeignPrice: Number(adjUnitPrice),
                            overrideRateRial: tomanToRial(Number(adjRateToman)),
                            estimatedShippingRial: tomanToRial(Number(adjShippingToman)),
                            serviceFeeRial: tomanToRial(Number(adjFeeToman)),
                            reason: adjReason.trim(),
                            creditOverpaymentToWallet: creditOverpayment
                          })
                        }),
                      "پیش‌فاکتور با موفقیت اصلاح شد."
                    )
                  }
                  className="btn-primary"
                >
                  ثبت اصلاح قیمت
                </button>
              </div>
            )}

            {tab === "status" && (
              <div className="space-y-3">
                <div className="grid gap-3 sm:grid-cols-2">
                  <div>
                    <label className="mb-1 block text-xs font-semibold">وضعیت جدید</label>
                    <select value={nextStatus} onChange={(e) => setNextStatus(e.target.value)} className="input-field">
                      {WORKFLOW_STATUSES.map((s) => (
                        <option key={s} value={s}>
                          {PROXY_STATUS_META[s]?.label || s}
                        </option>
                      ))}
                    </select>
                  </div>
                  <div>
                    <label className="mb-1 block text-xs font-semibold">شماره سفارش سایت مبدأ</label>
                    <input value={sourceRef} onChange={(e) => setSourceRef(e.target.value)} className="input-field" dir="ltr" placeholder="TR-984512" />
                  </div>
                  <div>
                    <label className="mb-1 block text-xs font-semibold">هزینه واقعی ارزی ({order.currencyCode})</label>
                    <input type="number" step="0.01" value={actualCost} onChange={(e) => setActualCost(e.target.value)} className="input-field tabular-nums" dir="ltr" />
                  </div>
                  <div>
                    <label className="mb-1 block text-xs font-semibold">کد رهگیری بین‌المللی</label>
                    <input value={intlTrack} onChange={(e) => setIntlTrack(e.target.value)} className="input-field" dir="ltr" />
                  </div>
                  <div>
                    <label className="mb-1 block text-xs font-semibold">شرکت پست / تیپاکس داخلی</label>
                    <input value={domesticCarrier} onChange={(e) => setDomesticCarrier(e.target.value)} className="input-field" placeholder="پست پیشتاز / تیپاکس" />
                  </div>
                  <div>
                    <label className="mb-1 block text-xs font-semibold">کد رهگیری داخلی</label>
                    <input value={domesticTrack} onChange={(e) => setDomesticTrack(e.target.value)} className="input-field" dir="ltr" />
                  </div>
                </div>
                <div>
                  <label className="mb-1 block text-xs font-semibold">یادداشت برای مشتری</label>
                  <input value={statusNote} onChange={(e) => setStatusNote(e.target.value)} className="input-field" placeholder="بسته خریداری شد و به انبار استانبول ارسال می‌شود." />
                </div>
                <button
                  type="button"
                  disabled={busy}
                  onClick={() =>
                    runAction(
                      () =>
                        apiRequest<ProxyOrder>(`/api/v1/admin/proxy-orders/${order.proxyOrderId}/status`, {
                          method: "POST",
                          body: JSON.stringify({
                            status: nextStatus,
                            sourceOrderReference: sourceRef || null,
                            actualForeignCost: actualCost ? Number(actualCost) : null,
                            internationalTrackingCode: intlTrack || null,
                            domesticCarrier: domesticCarrier || null,
                            domesticTrackingCode: domesticTrack || null,
                            note: statusNote || null
                          })
                        }),
                      "وضعیت سفارش به‌روزرسانی شد."
                    )
                  }
                  className="btn-dark"
                >
                  ذخیرهٔ وضعیت و رهگیری
                </button>
              </div>
            )}

            {tab === "refund" && (
              <div className="space-y-3">
                <div className="rounded-xl bg-surface-subtle p-3 text-xs text-ink-muted">
                  حداکثر مبلغ قابل بازگشت:{" "}
                  <strong className="text-ink tabular-nums">{formatToman(netPaidRial)}</strong>
                </div>
                <div className="grid gap-3 sm:grid-cols-2">
                  <div>
                    <label className="mb-1 block text-xs font-semibold">مبلغ بازگشت (تومان)</label>
                    <input type="number" min="1" value={refundToman} onChange={(e) => setRefundToman(e.target.value)} className="input-field tabular-nums" dir="ltr" />
                  </div>
                  <div>
                    <label className="mb-1 block text-xs font-semibold">شماره پیگیری بانکی (اختیاری)</label>
                    <input value={bankRef} onChange={(e) => setBankRef(e.target.value)} className="input-field" dir="ltr" />
                  </div>
                </div>
                <label className="flex items-center gap-2 text-xs font-semibold text-ink">
                  <input type="checkbox" checked={refundToWallet} onChange={(e) => setRefundToWallet(e.target.checked)} className="h-4 w-4 rounded accent-brand" />
                  واریز به کیف پول کاربر (در غیر این صورت به‌عنوان عودت کارت‌به‌کارت ثبت می‌شود)
                </label>
                <div>
                  <label className="mb-1 block text-xs font-semibold">دلیل بازگشت وجه</label>
                  <input value={refundReason} onChange={(e) => setRefundReason(e.target.value)} className="input-field" placeholder="مثلاً: اتمام موجودی سایز در سایت مبدأ" />
                </div>
                <button
                  type="button"
                  disabled={busy || netPaidRial <= 0}
                  onClick={() =>
                    runAction(
                      () =>
                        apiRequest<ProxyOrder>(`/api/v1/admin/proxy-orders/${order.proxyOrderId}/refund`, {
                          method: "POST",
                          body: JSON.stringify({
                            amountRial: refundToman ? tomanToRial(Number(refundToman)) : null,
                            refundToWallet,
                            bankReference: bankRef || null,
                            reason: refundReason || null
                          })
                        }),
                      "بازگشت وجه با موفقیت ثبت شد."
                    )
                  }
                  className="btn-primary bg-rose-700"
                >
                  ثبت بازگشت وجه
                </button>
              </div>
            )}
          </div>

          {/* History */}
          {order.history?.length > 0 && (
            <div className="card p-4">
              <div className="mb-3 text-sm font-bold text-ink">تاریخچهٔ تغییرات</div>
              <div className="space-y-2 text-xs">
                {order.history.map((h, i) => (
                  <div key={i} className="flex flex-wrap items-center justify-between gap-2 rounded-lg bg-surface-subtle px-3 py-2">
                    <div>
                      <span className="font-bold text-ink">
                        {PROXY_STATUS_META[h.toStatus]?.label || h.toStatus}
                      </span>
                      {h.note && <span className="mr-2 text-ink-muted">— {h.note}</span>}
                    </div>
                    <span className="text-ink-faint">{formatPersianDate(h.changedAtUtc)}</span>
                  </div>
                ))}
              </div>
            </div>
          )}
        </div>
      </div>
    </div>
  );
}

function Row({ label, value, bold, accent = "text-ink" }: { label: string; value: string; bold?: boolean; accent?: string }) {
  return (
    <div className="flex items-center justify-between gap-2">
      <span className="text-ink-muted">{label}</span>
      <span className={`${bold ? "font-extrabold" : "font-semibold"} ${accent}`}>{value}</span>
    </div>
  );
}

function TabBtn({
  active,
  onClick,
  icon: Icon,
  label
}: {
  active: boolean;
  onClick: () => void;
  icon: React.ComponentType<{ className?: string }>;
  label: string;
}) {
  return (
    <button
      type="button"
      onClick={onClick}
      className={`inline-flex items-center gap-1.5 rounded-xl px-3 py-2 text-xs font-semibold transition ${
        active ? "bg-brand text-white" : "bg-surface-subtle text-ink-muted hover:text-ink"
      }`}
    >
      <Icon className="h-3.5 w-3.5" />
      {label}
    </button>
  );
}

export default function AdminProxyOrdersPage() {
  return (
    <Suspense fallback={<div className="card p-10 text-center text-sm text-ink-muted">در حال بارگذاری...</div>}>
      <AdminProxyOrdersInner />
    </Suspense>
  );
}
