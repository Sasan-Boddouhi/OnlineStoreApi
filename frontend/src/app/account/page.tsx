"use client";

import { Suspense, useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { CheckCircle2, Globe, Loader2, LogOut, Package, ShieldCheck, UploadCloud, Wallet, X } from "lucide-react";
import { useApp } from "@/components/AppProvider";
import { ApiError, apiRequest, getReceiptPreviewUrl } from "@/lib/client-api";
import { formatNumberFa, formatPersianDate, formatToman, ORDER_STATUS_LABELS, PROXY_STATUS_META } from "@/lib/money";
import type { OrderSummary, PagedResult, ProxyOrder } from "@/lib/api-types";

function AccountInner() {
  const router = useRouter();
  const searchParams = useSearchParams();
  const newOrderNum = searchParams.get("newOrder");
  const { user, isAdmin, authLoading, settings, logout, showToast } = useApp();

  const [orders, setOrders] = useState<OrderSummary[]>([]);
  const [proxyOrders, setProxyOrders] = useState<ProxyOrder[]>([]);
  const [walletBalance, setWalletBalance] = useState(0);

  // Regular order bank-transfer receipt upload modal
  const [receiptOrder, setReceiptOrder] = useState<OrderSummary | null>(null);
  const [receiptRef, setReceiptRef] = useState("");
  const [receiptFile, setReceiptFile] = useState<File | null>(null);
  const [uploading, setUploading] = useState(false);
  const [uploadError, setUploadError] = useState<string | null>(null);

  const loadAccountData = useCallback(() => {
    void apiRequest<PagedResult<OrderSummary>>("/api/v1/orders?pageSize=10").then((r) => setOrders(r.items || [])).catch(() => {});
    void apiRequest<PagedResult<ProxyOrder>>("/api/v1/proxy-orders/my?pageSize=10").then((r) => setProxyOrders(r.items || [])).catch(() => {});
    void apiRequest<{ balanceRial: number }>("/api/v1/wallet/me").then((w) => setWalletBalance(w.balanceRial || 0)).catch(() => {});
  }, []);

  useEffect(() => {
    if (!authLoading && !user) {
      router.push("/auth?next=/account");
      return;
    }
    if (!user) return;
    loadAccountData();
  }, [user, authLoading, router, loadAccountData]);

  if (!user) return null;

  const displayName = (user.fullName || `${user.firstName || ""} ${user.lastName || ""}`).trim() || user.phoneNumber;

  const handleUploadOrderReceipt = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!receiptOrder) return;
    setUploading(true);
    setUploadError(null);
    try {
      let updated: OrderSummary;
      if (receiptFile) {
        const fd = new FormData();
        fd.append("file", receiptFile);
        if (receiptRef.trim()) fd.append("reference", receiptRef.trim());
        updated = await apiRequest<OrderSummary>(`/api/v1/orders/${receiptOrder.orderId}/bank-transfer/receipt/upload`, {
          method: "POST",
          body: fd
        });
      } else {
        updated = await apiRequest<OrderSummary>(`/api/v1/orders/${receiptOrder.orderId}/bank-transfer/receipt`, {
          method: "POST",
          body: JSON.stringify({ reference: receiptRef.trim() })
        });
      }
      setOrders((prev) => prev.map((o) => (o.orderId === updated.orderId ? updated : o)));
      setReceiptOrder(null);
      setReceiptFile(null);
      setReceiptRef("");
      showToast("فیش واریزی با موفقیت ارسال شد.");
    } catch (err) {
      setUploadError(err instanceof ApiError ? err.message : "ارسال فیش ناموفق بود.");
    } finally {
      setUploading(false);
    }
  };

  return (
    <div className="mx-auto max-w-6xl px-4 py-10">
      <div className="mb-8 flex flex-wrap items-center justify-between gap-4">
        <div>
          <h1 className="text-2xl font-black text-ink">سلام، {displayName}</h1>
          <p className="mt-1 text-xs text-ink-muted tabular-nums" dir="ltr">{user.phoneNumber}</p>
        </div>
        <div className="flex gap-2">
          {isAdmin && (
            <Link href="/admin" className="btn-dark text-xs">
              <ShieldCheck className="h-4 w-4" />
              پنل مدیریت
            </Link>
          )}
          <button type="button" onClick={async () => { await logout(); router.push("/"); }} className="btn-secondary text-xs">
            <LogOut className="h-4 w-4" />
            خروج
          </button>
        </div>
      </div>

      {newOrderNum && (
        <div className="mb-6 flex items-center gap-2.5 rounded-2xl border border-emerald-200 bg-emerald-50 px-5 py-4 text-sm font-bold text-emerald-900">
          <CheckCircle2 className="h-5 w-5 shrink-0 text-emerald-700" />
          <span>سفارش شما با شماره <span className="tabular-nums" dir="ltr">{newOrderNum}</span> با موفقیت ثبت شد!</span>
        </div>
      )}

      {/* KPI Cards */}
      <div className="mb-8 grid gap-4 sm:grid-cols-3">
        <div className="card flex items-center gap-4 p-5">
          <div className="flex h-11 w-11 items-center justify-center rounded-xl bg-brand-soft text-brand">
            <Globe className="h-5 w-5" />
          </div>
          <div>
            <div className="text-xs text-ink-muted">سفارش‌های خرید از ترکیه</div>
            <div className="text-xl font-black text-ink tabular-nums">{formatNumberFa(proxyOrders.length)}</div>
          </div>
        </div>
        <div className="card flex items-center gap-4 p-5">
          <div className="flex h-11 w-11 items-center justify-center rounded-xl bg-surface-subtle text-ink">
            <Package className="h-5 w-5" />
          </div>
          <div>
            <div className="text-xs text-ink-muted">سفارش‌های فروشگاه</div>
            <div className="text-xl font-black text-ink tabular-nums">{formatNumberFa(orders.length)}</div>
          </div>
        </div>
        <div className="card flex items-center gap-4 p-5">
          <div className="flex h-11 w-11 items-center justify-center rounded-xl bg-emerald-50 text-emerald-700">
            <Wallet className="h-5 w-5" />
          </div>
          <div>
            <div className="text-xs text-ink-muted">موجودی کیف پول</div>
            <div className="text-lg font-black text-ink tabular-nums">{formatToman(walletBalance)}</div>
          </div>
        </div>
      </div>

      {/* Recent Proxy Orders */}
      <div className="card mb-8 p-6">
        <div className="mb-4 flex items-center justify-between">
          <h2 className="text-base font-extrabold text-ink">سفارش‌های خرید با لینک (ترکیه / خارج)</h2>
          <Link href="/account/proxy-orders" className="text-xs font-bold text-brand hover:underline">مشاهدهٔ همه ←</Link>
        </div>
        {proxyOrders.length === 0 ? (
          <div className="py-6 text-center text-sm text-ink-muted">
            هنوز سفارش لینکی ثبت نکرده‌اید. <Link href="/turkey" className="font-bold text-brand underline">ثبت اولین سفارش</Link>
          </div>
        ) : (
          <div className="divide-y divide-line">
            {proxyOrders.map((po) => {
              const meta = PROXY_STATUS_META[po.status] || { label: po.status, color: "bg-stone-100" };
              return (
                <Link key={po.proxyOrderId} href={`/account/proxy-orders/${po.proxyOrderId}`} className="flex flex-wrap items-center justify-between gap-3 py-3.5 hover:opacity-80">
                  <div>
                    <div className="text-sm font-bold text-ink">{po.productTitle || po.storeDomain}</div>
                    <div className="mt-0.5 text-xs text-ink-muted tabular-nums">{po.orderNumber} · {formatPersianDate(po.createdAtUtc)}</div>
                  </div>
                  <div className="flex items-center gap-3">
                    <span className="text-sm font-extrabold text-ink tabular-nums">{formatToman(po.effectivePayableRial)}</span>
                    <span className={`badge ${meta.color}`}>{meta.label}</span>
                  </div>
                </Link>
              );
            })}
          </div>
        )}
      </div>

      {/* Regular Store Orders */}
      <div className="card p-6">
        <h2 className="mb-4 text-base font-extrabold text-ink">سفارش‌های اخیر فروشگاه</h2>
        {orders.length === 0 ? (
          <div className="py-6 text-center text-sm text-ink-muted">سفارشی ثبت نشده است.</div>
        ) : (
          <div className="divide-y divide-line">
            {orders.map((o) => {
              const needsBankReceipt = o.paymentMethod === "BankTransfer" && !o.paidAtUtc && o.status === "Pending";
              return (
                <div key={o.orderId} className="flex flex-wrap items-center justify-between gap-3 py-3.5">
                  <div>
                    <div className="text-sm font-bold text-ink tabular-nums">{o.orderNumber}</div>
                    <div className="text-xs text-ink-muted">
                      {formatPersianDate(o.orderDate)} · {o.paymentMethod === "BankTransfer" ? "کارت‌به‌کارت" : o.paymentMethod}
                      {o.bankTransferReceiptReference ? ` · پیگیری: ${o.bankTransferReceiptReference}` : ""}
                    </div>
                  </div>
                  <div className="flex flex-wrap items-center gap-2.5">
                    <span className="text-sm font-extrabold text-ink tabular-nums">{formatToman(o.totalAmount)}</span>
                    <span className="badge bg-surface-subtle text-ink">{ORDER_STATUS_LABELS[o.status] || o.status}</span>
                    {needsBankReceipt && (
                      <button
                        type="button"
                        onClick={() => {
                          setReceiptOrder(o);
                          setReceiptRef(o.bankTransferReceiptReference || "");
                          setReceiptFile(null);
                          setUploadError(null);
                        }}
                        className="btn-primary px-3 py-1.5 text-xs"
                      >
                        <UploadCloud className="h-3.5 w-3.5" />
                        {o.bankTransferReceiptReference ? "ویرایش فیش" : "ارسال فیش واریز"}
                      </button>
                    )}
                  </div>
                </div>
              );
            })}
          </div>
        )}
      </div>

      {/* Regular Order Bank-Transfer Receipt Modal */}
      {receiptOrder && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 p-4">
          <form onSubmit={handleUploadOrderReceipt} className="w-full max-w-md space-y-4 rounded-2xl bg-white p-6 shadow-2xl">
            <div className="flex items-center justify-between border-b border-line pb-3">
              <h3 className="text-base font-black text-ink">ارسال فیش واریز سفارش {receiptOrder.orderNumber}</h3>
              <button type="button" onClick={() => setReceiptOrder(null)} className="rounded-lg p-1 hover:bg-surface-subtle">
                <X className="h-5 w-5" />
              </button>
            </div>
            <div className="rounded-xl bg-amber-50 p-3 text-xs leading-6 text-amber-900">
              <div className="font-bold">مبلغ قابل واریز: {formatToman(receiptOrder.totalAmount)}</div>
              {settings.bankTransferInstructions && (
                <div className="mt-1 whitespace-pre-line">{settings.bankTransferInstructions}</div>
              )}
            </div>
            <div>
              <label className="mb-1 block text-xs font-bold text-ink">شماره پیگیری بانکی</label>
              <input required dir="ltr" value={receiptRef} onChange={(e) => setReceiptRef(e.target.value)} className="input-field text-left tabular-nums" placeholder="123456789" />
            </div>
            <div>
              <label className="mb-1 block text-xs font-bold text-ink">تصویر فیش (اختیاری)</label>
              <label className="flex cursor-pointer items-center justify-center gap-2 rounded-xl border border-dashed border-brand/40 bg-surface-warm px-4 py-3 text-xs font-semibold text-brand">
                <UploadCloud className="h-4 w-4" />
                {receiptFile ? receiptFile.name : "انتخاب تصویر فیش"}
                <input type="file" accept="image/jpeg,image/png,image/webp" className="hidden" onChange={(e) => setReceiptFile(e.target.files?.[0] || null)} />
              </label>
            </div>
            {receiptOrder.bankTransferReceiptUrl && (
              <img src={getReceiptPreviewUrl(receiptOrder.bankTransferReceiptUrl) || ""} alt="فیش فعلی" className="max-h-40 rounded-xl border border-line object-contain" />
            )}
            {uploadError && <div className="rounded-xl bg-red-50 p-3 text-xs text-red-700">{uploadError}</div>}
            <button type="submit" disabled={uploading} className="btn-primary w-full">
              {uploading ? <Loader2 className="h-4 w-4 animate-spin" /> : null}
              ثبت فیش واریزی
            </button>
          </form>
        </div>
      )}
    </div>
  );
}

export default function AccountPage() {
  return (
    <Suspense fallback={<div className="mx-auto max-w-6xl px-4 py-16 text-center text-sm text-ink-muted">در حال بارگذاری...</div>}>
      <AccountInner />
    </Suspense>
  );
}
