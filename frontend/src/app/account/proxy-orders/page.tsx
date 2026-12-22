"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import { useApp } from "@/components/AppProvider";
import { apiRequest } from "@/lib/client-api";
import { formatForeign, formatPersianDate, formatToman, PROXY_STATUS_META } from "@/lib/money";
import type { PagedResult, ProxyOrder } from "@/lib/api-types";

export default function MyProxyOrdersPage() {
  const { user, authLoading } = useApp();
  const [items, setItems] = useState<ProxyOrder[]>([]);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    if (authLoading) return;
    if (!user) return;
    void apiRequest<PagedResult<ProxyOrder>>("/api/v1/proxy-orders/my?pageSize=50")
      .then((res) => setItems(res.items))
      .finally(() => setLoading(false));
  }, [user, authLoading]);

  if (!user && !authLoading) {
    return (
      <div className="mx-auto max-w-md px-4 py-20 text-center">
        <div className="card p-8">
          <Link href="/auth?next=/account/proxy-orders" className="btn-primary w-full">ورود به حساب</Link>
        </div>
      </div>
    );
  }

  return (
    <div className="mx-auto max-w-6xl px-4 py-10">
      <div className="mb-6 flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-2xl font-black text-ink">سفارش‌های خرید از ترکیه من</h1>
        <Link href="/turkey" className="btn-primary text-xs">ثبت سفارش جدید با لینک</Link>
      </div>

      {loading ? (
        <div className="card p-10 text-center text-sm text-ink-muted">در حال بارگذاری...</div>
      ) : items.length === 0 ? (
        <div className="card p-10 text-center text-sm text-ink-muted">هنوز سفارشی ثبت نکرده‌اید.</div>
      ) : (
        <div className="space-y-3">
          {items.map((po) => {
            const meta = PROXY_STATUS_META[po.status] || { label: po.status, color: "bg-stone-100" };
            return (
              <Link key={po.proxyOrderId} href={`/account/proxy-orders/${po.proxyOrderId}`} className="card flex flex-wrap items-center justify-between gap-4 p-5 transition hover:border-brand/40">
                <div>
                  <div className="flex items-center gap-2">
                    <span className="text-sm font-black text-ink tabular-nums">{po.orderNumber}</span>
                    <span className={`badge ${meta.color}`}>{meta.label}</span>
                  </div>
                  <div className="mt-1 text-sm font-semibold text-ink">{po.productTitle || po.storeDomain}</div>
                  <div className="mt-0.5 text-xs text-ink-muted">
                    {formatForeign(po.unitForeignPrice * po.quantity, po.currencyCode)} · {formatPersianDate(po.createdAtUtc)}
                  </div>
                </div>
                <div className="text-left">
                  <div className="text-base font-black text-brand tabular-nums">{formatToman(po.effectivePayableRial)}</div>
                  {po.remainingDueRial > 0 && po.status === "AwaitingPayment" && (
                    <div className="mt-1 text-[11px] font-semibold text-amber-700">نیازمند ارسال فیش واریز</div>
                  )}
                </div>
              </Link>
            );
          })}
        </div>
      )}
    </div>
  );
}
