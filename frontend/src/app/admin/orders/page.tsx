"use client";

import { useCallback, useEffect, useState } from "react";
import { CheckCircle2, ExternalLink, PackageCheck, RefreshCw, Truck, X } from "lucide-react";
import type { OrderSummary, PagedResult } from "@/lib/api-types";
import { ApiError, apiRequest, getReceiptPreviewUrl } from "@/lib/client-api";
import { ORDER_STATUS_LABELS, formatNumberFa, formatPersianDate, formatToman } from "@/lib/money";

export default function AdminOrdersPage() {
  const [data, setData] = useState<PagedResult<OrderSummary> | null>(null);
  const [page, setPage] = useState(1);
  const [loading, setLoading] = useState(true);
  const [selected, setSelected] = useState<OrderSummary | null>(null);
  const [msg, setMsg] = useState<{ type: "ok" | "err"; text: string } | null>(null);

  // Ship form
  const [carrier, setCarrier] = useState("پست پیشتاز");
  const [tracking, setTracking] = useState("");
  const [busy, setBusy] = useState(false);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const res = await apiRequest<PagedResult<OrderSummary>>(`/api/v1/orders/admin?pageNumber=${page}&pageSize=20`);
      setData(res);
    } catch (e) {
      setMsg({ type: "err", text: e instanceof ApiError ? e.message : "خطا در دریافت سفارش‌ها" });
    } finally {
      setLoading(false);
    }
  }, [page]);

  useEffect(() => {
    void load();
  }, [load]);

  const act = async (path: string, body: unknown, okText: string) => {
    setBusy(true);
    setMsg(null);
    try {
      const updated = await apiRequest<OrderSummary>(path, {
        method: "POST",
        body: JSON.stringify(body)
      });
      setSelected(updated);
      setData((prev) =>
        prev ? { ...prev, items: prev.items.map((o) => (o.orderId === updated.orderId ? updated : o)) } : prev
      );
      setMsg({ type: "ok", text: okText });
    } catch (e) {
      setMsg({ type: "err", text: e instanceof ApiError ? e.message : "عملیات انجام نشد." });
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 className="text-2xl font-extrabold text-ink">سفارش‌های فروشگاه موجود</h1>
          <p className="mt-1 text-sm text-ink-muted">تأیید فیش کارت‌به‌کارت، ثبت ارسال و تحویل سفارش‌های عادی فروشگاه.</p>
        </div>
        <button type="button" onClick={load} className="btn-secondary py-2 text-xs">
          <RefreshCw className={`h-4 w-4 ${loading ? "animate-spin" : ""}`} />
          تازه‌سازی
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

      <div className="card overflow-hidden">
        {loading && !data ? (
          <div className="p-10 text-center text-sm text-ink-muted">در حال دریافت سفارش‌ها...</div>
        ) : !data || data.items.length === 0 ? (
          <div className="p-10 text-center text-sm text-ink-muted">هنوز سفارشی ثبت نشده است.</div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[700px] text-right text-sm">
              <thead className="border-b border-line bg-surface-subtle text-xs text-ink-muted">
                <tr>
                  <th className="px-4 py-3">سفارش</th>
                  <th className="px-4 py-3">مشتری</th>
                  <th className="px-4 py-3">مبلغ (تومان)</th>
                  <th className="px-4 py-3">پرداخت</th>
                  <th className="px-4 py-3">وضعیت</th>
                  <th className="px-4 py-3">عملیات</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-line">
                {data.items.map((o) => (
                  <tr key={o.orderId}>
                    <td className="px-4 py-3 font-bold tabular-nums">{o.orderNumber}</td>
                    <td className="px-4 py-3 text-xs">
                      <div className="font-semibold text-ink">{o.shippingFullName}</div>
                      <div className="text-ink-muted">{o.shippingPhoneNumber}</div>
                    </td>
                    <td className="px-4 py-3 font-bold tabular-nums">{formatToman(o.totalAmount)}</td>
                    <td className="px-4 py-3 text-xs text-ink-muted">{o.paymentMethod}</td>
                    <td className="px-4 py-3">
                      <span className="badge bg-surface-subtle text-ink">
                        {ORDER_STATUS_LABELS[o.status] || o.status}
                      </span>
                    </td>
                    <td className="px-4 py-3">
                      <button type="button" onClick={() => setSelected(o)} className="btn-secondary px-3 py-1.5 text-xs">
                        مدیریت
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}

        {data && data.totalPages > 1 && (
          <div className="flex items-center justify-between border-t border-line px-4 py-3 text-xs">
            <span className="text-ink-muted">
              صفحه {formatNumberFa(data.pageNumber)} از {formatNumberFa(data.totalPages)}
            </span>
            <div className="flex gap-2">
              <button type="button" disabled={!data.hasPrevious} onClick={() => setPage((p) => p - 1)} className="btn-secondary px-3 py-1.5 text-xs">قبلی</button>
              <button type="button" disabled={!data.hasNext} onClick={() => setPage((p) => p + 1)} className="btn-secondary px-3 py-1.5 text-xs">بعدی</button>
            </div>
          </div>
        )}
      </div>

      {selected && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 p-4">
          <div className="max-h-[90vh] w-full max-w-xl space-y-4 overflow-y-auto rounded-2xl bg-white p-6 shadow-2xl">
            <div className="flex items-center justify-between border-b border-line pb-3">
              <h2 className="text-lg font-extrabold text-ink tabular-nums">سفارش {selected.orderNumber}</h2>
              <button type="button" onClick={() => setSelected(null)} className="rounded-lg p-1 hover:bg-surface-subtle">
                <X className="h-5 w-5" />
              </button>
            </div>

            <div className="space-y-1 text-xs text-ink-muted">
              <div>مبلغ کل: <strong className="text-ink">{formatToman(selected.totalAmount)}</strong></div>
              <div>تاریخ ثبت: {formatPersianDate(selected.orderDate)}</div>
              <div>وضعیت فعلی: <strong className="text-ink">{ORDER_STATUS_LABELS[selected.status] || selected.status}</strong></div>
              {selected.bankTransferReceiptReference && (
                <div>شماره پیگیری فیش: <strong className="text-ink">{selected.bankTransferReceiptReference}</strong></div>
              )}
            </div>

            {selected.bankTransferReceiptUrl && (
              <div className="rounded-xl border border-line p-3">
                <div className="mb-2 text-xs font-bold">تصویر فیش واریز:</div>
                <img
                  src={getReceiptPreviewUrl(selected.bankTransferReceiptUrl) || ""}
                  alt="فیش بانکی"
                  className="max-h-56 w-auto rounded-lg object-contain"
                />
                <a
                  href={getReceiptPreviewUrl(selected.bankTransferReceiptUrl) || "#"}
                  target="_blank"
                  rel="noopener noreferrer"
                  className="mt-2 inline-flex items-center gap-1 text-xs font-bold text-brand hover:underline"
                >
                  باز کردن کامل <ExternalLink className="h-3.5 w-3.5" />
                </a>
              </div>
            )}

            <div className="space-y-3 border-t border-line pt-4">
              {selected.paymentMethod === "BankTransfer" && !selected.paidAtUtc && (
                <button
                  type="button"
                  disabled={busy}
                  onClick={() => act(`/api/v1/orders/${selected.orderId}/bank-transfer/confirm`, { note: "تأیید واریز از پنل ادمین" }, "واریز کارت‌به‌کارت تأیید شد.")}
                  className="btn-primary w-full bg-emerald-700"
                >
                  <CheckCircle2 className="h-4 w-4" />
                  تأیید واریز کارت‌به‌کارت
                </button>
              )}

              {(selected.status === "Processing" || selected.paidAtUtc) && selected.status !== "Shipped" && selected.status !== "Delivered" && (
                <div className="space-y-2 rounded-xl bg-surface-subtle p-3">
                  <div className="text-xs font-bold">ثبت ارسال</div>
                  <div className="grid gap-2 sm:grid-cols-2">
                    <input value={carrier} onChange={(e) => setCarrier(e.target.value)} className="input-field" placeholder="شرکت پستی" />
                    <input value={tracking} onChange={(e) => setTracking(e.target.value)} className="input-field" dir="ltr" placeholder="کد رهگیری" />
                  </div>
                  <button
                    type="button"
                    disabled={busy || !carrier.trim()}
                    onClick={() =>
                      act(
                        `/api/v1/orders/${selected.orderId}/ship`,
                        { carrierName: carrier.trim(), trackingNumber: tracking.trim() || null },
                        "سفارش به‌عنوان ارسال‌شده ثبت شد."
                      )
                    }
                    className="btn-dark w-full"
                  >
                    <Truck className="h-4 w-4" />
                    ثبت ارسال
                  </button>
                </div>
              )}

              {selected.status === "Shipped" && (
                <button
                  type="button"
                  disabled={busy}
                  onClick={() => act(`/api/v1/orders/${selected.orderId}/deliver`, {}, "سفارش به‌عنوان تحویل‌شده ثبت شد.")}
                  className="btn-primary w-full"
                >
                  <PackageCheck className="h-4 w-4" />
                  ثبت تحویل به مشتری
                </button>
              )}
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
