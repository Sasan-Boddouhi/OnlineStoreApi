"use client";

import { use, useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { Check, Copy, ExternalLink, Loader2, UploadCloud } from "lucide-react";
import type { ProxyOrder } from "@/lib/api-types";
import { apiRequest, ApiError, getReceiptPreviewUrl } from "@/lib/client-api";
import { formatForeign, formatPersianDate, formatToman, PROXY_STATUS_META } from "@/lib/money";

const FLOW_STEPS = [
  "ثبت و انتظار واریز",
  "بررسی فیش",
  "تأیید واریز",
  "در حال خرید",
  "خریداری شد",
  "ارسال به ایران",
  "رسیده به ایران",
  "ارسال داخلی",
  "تحویل شد"
];

export default function ProxyOrderDetailPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = use(params);
  const [order, setOrder] = useState<ProxyOrder | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const [reference, setReference] = useState("");
  const [file, setFile] = useState<File | null>(null);
  const [uploading, setUploading] = useState(false);
  const [msg, setMsg] = useState<string | null>(null);
  const [copied, setCopied] = useState(false);

  const load = useCallback(async () => {
    try {
      const data = await apiRequest<ProxyOrder>(`/api/v1/proxy-orders/${id}`);
      setOrder(data);
      setReference((prev) => prev || data.bankTransferReceiptReference || "");
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "خطا در بارگذاری سفارش");
    } finally {
      setLoading(false);
    }
  }, [id]);

  useEffect(() => { void load(); }, [load]);

  const handleUploadReceipt = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!order) return;
    setUploading(true);
    setError(null);
    setMsg(null);
    try {
      if (file) {
        const fd = new FormData();
        fd.append("file", file);
        if (reference.trim()) fd.append("reference", reference.trim());
        const updated = await apiRequest<ProxyOrder>(`/api/v1/proxy-orders/${order.proxyOrderId}/receipt/upload`, {
          method: "POST",
          body: fd
        });
        setOrder(updated);
      } else {
        const updated = await apiRequest<ProxyOrder>(`/api/v1/proxy-orders/${order.proxyOrderId}/receipt`, {
          method: "POST",
          body: JSON.stringify({ reference: reference.trim() })
        });
        setOrder(updated);
      }
      setFile(null);
      setMsg("فیش و شماره پیگیری ثبت شد؛ پس از بررسی ادمین، وضعیت به‌روز می‌شود.");
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "ثبت فیش ناموفق بود.");
    } finally {
      setUploading(false);
    }
  };

  if (loading) return <div className="mx-auto max-w-4xl px-4 py-16 text-center text-sm text-ink-muted">در حال بارگذاری...</div>;
  if (!order) return <div className="mx-auto max-w-4xl px-4 py-16 text-center text-sm text-red-700">{error || "سفارش یافت نشد."}</div>;

  const meta = PROXY_STATUS_META[order.status] || { label: order.status, color: "bg-stone-100", step: 0 };
  const canUploadReceipt = order.status === "AwaitingPayment" || order.status === "AdjustmentRequired" || order.status === "ReceiptSubmitted";
  const receiptPreview = getReceiptPreviewUrl(order.bankTransferReceiptUrl);

  return (
    <div className="mx-auto max-w-5xl px-4 py-10">
      <div className="mb-6 flex flex-wrap items-center justify-between gap-3">
        <div>
          <Link href="/account/proxy-orders" className="text-xs font-semibold text-ink-muted hover:text-brand">← بازگشت به سفارش‌های من</Link>
          <div className="mt-2 flex flex-wrap items-center gap-3">
            <h1 className="text-2xl font-black text-ink tabular-nums">{order.orderNumber}</h1>
            <span className={`badge ${meta.color}`}>{meta.label}</span>
          </div>
        </div>
        <a href={order.productUrl} target="_blank" rel="noopener noreferrer" className="btn-secondary text-xs">
          مشاهدهٔ لینک محصول
          <ExternalLink className="h-3.5 w-3.5" />
        </a>
      </div>

      {/* Stepper */}
      {meta.step > 0 && (
        <div className="card mb-6 overflow-x-auto p-5">
          <div className="flex min-w-[680px] items-center justify-between gap-2">
            {FLOW_STEPS.map((label, idx) => {
              const stepNum = idx + 1;
              const done = meta.step >= stepNum;
              return (
                <div key={label} className="flex flex-1 flex-col items-center text-center">
                  <div className={`flex h-7 w-7 items-center justify-center rounded-full text-xs font-bold ${done ? "bg-brand text-white" : "bg-surface-subtle text-ink-faint"}`}>
                    {done ? <Check className="h-3.5 w-3.5" /> : stepNum}
                  </div>
                  <span className={`mt-1.5 text-[10px] ${done ? "font-bold text-ink" : "text-ink-faint"}`}>{label}</span>
                </div>
              );
            })}
          </div>
        </div>
      )}

      <div className="grid gap-6 lg:grid-cols-12">
        <div className="space-y-6 lg:col-span-7">
          {/* Card-to-Card Payment Box */}
          {canUploadReceipt && (
            <div className="card border-brand/30 bg-brand-soft/30 p-6">
              <h2 className="text-base font-extrabold text-ink">اطلاعات واریز کارت‌به‌کارت</h2>
              <p className="mt-1 text-xs text-ink-muted">
                مبلغ دقیق <strong className="text-brand tabular-nums">{formatToman(order.remainingDueRial || order.effectivePayableRial)}</strong> را واریز کرده و تصویر فیش و شماره پیگیری را ثبت کنید.
              </p>

              <div className="mt-4 flex items-start justify-between gap-3 rounded-xl border border-line bg-white p-4">
                <div className="whitespace-pre-line text-sm font-bold leading-7 text-ink">
                  {order.bankTransferInstructions || "شماره کارت فروشگاه هنوز در تنظیمات مدیریت ثبت نشده است."}
                </div>
                {order.bankTransferInstructions && (
                  <button
                    type="button"
                    onClick={() => {
                      navigator.clipboard?.writeText(order.bankTransferInstructions || "");
                      setCopied(true);
                      setTimeout(() => setCopied(false), 2000);
                    }}
                    className="btn-secondary shrink-0 px-3 py-2 text-xs"
                  >
                    {copied ? <Check className="h-3.5 w-3.5 text-emerald-600" /> : <Copy className="h-3.5 w-3.5" />}
                    {copied ? "کپی شد" : "کپی"}
                  </button>
                )}
              </div>

              {order.adjustmentReason && (
                <div className="mt-3 rounded-xl border border-amber-200 bg-amber-50 p-3 text-xs text-amber-900">
                  <strong>یادداشت بررسی:</strong> {order.adjustmentReason}
                </div>
              )}

              <form onSubmit={handleUploadReceipt} className="mt-5 space-y-3">
                <div>
                  <label className="mb-1 block text-xs font-semibold text-ink">شماره پیگیری / ارجاع بانکی</label>
                  <input required dir="ltr" value={reference} onChange={(e) => setReference(e.target.value)} className="input-field text-left tabular-nums" placeholder="مثلاً 123456789" />
                </div>
                <div>
                  <label className="mb-1 block text-xs font-semibold text-ink">تصویر فیش واریز (JPG/PNG/WEBP)</label>
                  <label className="flex cursor-pointer items-center justify-center gap-2 rounded-xl border border-dashed border-brand/40 bg-white px-4 py-4 text-xs font-semibold text-brand hover:bg-brand-soft/40">
                    <UploadCloud className="h-4 w-4" />
                    {file ? file.name : "انتخاب تصویر فیش"}
                    <input type="file" accept="image/jpeg,image/png,image/webp" className="hidden" onChange={(e) => setFile(e.target.files?.[0] || null)} />
                  </label>
                </div>
                {msg && <div className="rounded-xl bg-emerald-50 p-3 text-xs text-emerald-800">{msg}</div>}
                {error && <div className="rounded-xl bg-red-50 p-3 text-xs text-red-700">{error}</div>}
                <button type="submit" disabled={uploading} className="btn-primary w-full">
                  {uploading ? <Loader2 className="h-4 w-4 animate-spin" /> : null}
                  ارسال فیش واریزی برای تأیید
                </button>
              </form>
            </div>
          )}

          {/* Product Details */}
          <div className="card p-6">
            <h2 className="mb-4 text-base font-extrabold text-ink">جزئیات کالا و رهگیری</h2>
            <dl className="grid gap-3 text-sm sm:grid-cols-2">
              <Info label="فروشگاه مبدأ" value={order.storeDomain} ltr />
              <Info label="عنوان کالا" value={order.productTitle || "—"} />
              <Info label="قیمت ارزی" value={`${formatForeign(order.unitForeignPrice, order.currencyCode)} × ${order.quantity}`} />
              <Info label="سایز / رنگ" value={`${order.selectedSize || "—"} / ${order.selectedColor || "—"}`} />
              {order.sourceOrderReference && <Info label="کد سفارش خرید در ترکیه" value={order.sourceOrderReference} ltr />}
              {order.internationalTrackingCode && <Info label="کد رهگیری بار بین‌المللی" value={order.internationalTrackingCode} ltr />}
              {order.domesticCarrier && <Info label="شرکت ارسال داخلی" value={order.domesticCarrier} />}
              {order.domesticTrackingCode && <Info label="کد رهگیری پست داخلی" value={order.domesticTrackingCode} ltr />}
            </dl>
          </div>

          {/* History */}
          <div className="card p-6">
            <h2 className="mb-4 text-base font-extrabold text-ink">تاریخچهٔ وضعیت</h2>
            <div className="space-y-3">
              {order.history.map((h, i) => (
                <div key={i} className="flex items-start justify-between gap-3 border-b border-line/60 pb-2.5 text-xs last:border-0">
                  <div>
                    <span className="font-bold text-ink">{PROXY_STATUS_META[h.toStatus]?.label || h.toStatus}</span>
                    {h.note && <div className="mt-0.5 text-ink-muted">{h.note}</div>}
                  </div>
                  <span className="shrink-0 text-ink-faint">{formatPersianDate(h.changedAtUtc)}</span>
                </div>
              ))}
            </div>
          </div>
        </div>

        {/* Summary & Uploaded Receipt */}
        <aside className="space-y-6 lg:col-span-5">
          <div className="card space-y-3 p-6 text-sm">
            <h3 className="text-base font-extrabold text-ink">جزئیات مالی (تومان)</h3>
            <div className="flex justify-between"><span className="text-ink-muted">نرخ قفل‌شده</span><span className="tabular-nums">{formatToman(order.lockedRateRial)}</span></div>
            <div className="flex justify-between"><span className="text-ink-muted">ارزش کالا</span><span className="tabular-nums">{formatToman(order.itemsRial)}</span></div>
            <div className="flex justify-between"><span className="text-ink-muted">کارمزد خرید</span><span className="tabular-nums">{formatToman(order.serviceFeeRial)}</span></div>
            <div className="flex justify-between"><span className="text-ink-muted">برآورد حمل</span><span className="tabular-nums">{formatToman(order.estimatedShippingRial)}</span></div>
            <div className="border-t border-line pt-3 flex justify-between font-black">
              <span>مبلغ مؤثر سفارش</span>
              <span className="text-brand tabular-nums">{formatToman(order.effectivePayableRial)}</span>
            </div>
            <div className="flex justify-between text-xs"><span className="text-ink-muted">پرداخت‌شده</span><span className="tabular-nums text-emerald-700">{formatToman(order.paidAmountRial)}</span></div>
            {order.refundedAmountRial > 0 && (
              <div className="flex justify-between text-xs"><span className="text-ink-muted">برگشت داده‌شده</span><span className="tabular-nums text-rose-700">{formatToman(order.refundedAmountRial)}</span></div>
            )}
          </div>

          {receiptPreview && (
            <div className="card p-5">
              <h3 className="mb-3 text-sm font-extrabold text-ink">تصویر فیش بارگذاری‌شده</h3>
              <img src={receiptPreview} alt="فیش واریز" className="w-full rounded-xl border border-line object-contain" />
            </div>
          )}
        </aside>
      </div>
    </div>
  );
}

function Info({ label, value, ltr }: { label: string; value: string; ltr?: boolean }) {
  return (
    <div className="rounded-xl bg-surface-subtle p-3">
      <dt className="text-[11px] text-ink-muted">{label}</dt>
      <dd className={`mt-1 font-semibold text-ink ${ltr ? "text-left" : ""}`} dir={ltr ? "ltr" : undefined}>{value}</dd>
    </div>
  );
}
