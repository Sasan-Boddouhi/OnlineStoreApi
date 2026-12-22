"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { Globe, LogOut, Package, ShieldCheck, Wallet } from "lucide-react";
import { useApp } from "@/components/AppProvider";
import { apiRequest } from "@/lib/client-api";
import { formatPersianDate, formatToman, ORDER_STATUS_LABELS, PROXY_STATUS_META } from "@/lib/money";
import type { OrderSummary, PagedResult, ProxyOrder } from "@/lib/api-types";

export default function AccountPage() {
  const router = useRouter();
  const { user, isAdmin, authLoading, logout } = useApp();
  const [orders, setOrders] = useState<OrderSummary[]>([]);
  const [proxyOrders, setProxyOrders] = useState<ProxyOrder[]>([]);
  const [walletBalance, setWalletBalance] = useState(0);

  useEffect(() => {
    if (!authLoading && !user) {
      router.push("/auth?next=/account");
      return;
    }
    if (!user) return;
    void apiRequest<PagedResult<OrderSummary>>("/api/v1/orders?pageSize=5").then((r) => setOrders(r.items)).catch(() => {});
    void apiRequest<PagedResult<ProxyOrder>>("/api/v1/proxy-orders/my?pageSize=5").then((r) => setProxyOrders(r.items)).catch(() => {});
    void apiRequest<{ balanceRial: number }>("/api/v1/wallet/me").then((w) => setWalletBalance(w.balanceRial)).catch(() => {});
  }, [user, authLoading, router]);

  if (!user) return null;

  return (
    <div className="mx-auto max-w-6xl px-4 py-10">
      <div className="mb-8 flex flex-wrap items-center justify-between gap-4">
        <div>
          <h1 className="text-2xl font-black text-ink">سلام، {user.firstName} {user.lastName}</h1>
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

      {/* KPI Cards */}
      <div className="mb-8 grid gap-4 sm:grid-cols-3">
        <div className="card flex items-center gap-4 p-5">
          <div className="flex h-11 w-11 items-center justify-center rounded-xl bg-brand-soft text-brand">
            <Globe className="h-5 w-5" />
          </div>
          <div>
            <div className="text-xs text-ink-muted">سفارش‌های خرید از ترکیه</div>
            <div className="text-xl font-black text-ink tabular-nums">{proxyOrders.length}</div>
          </div>
        </div>
        <div className="card flex items-center gap-4 p-5">
          <div className="flex h-11 w-11 items-center justify-center rounded-xl bg-surface-subtle text-ink">
            <Package className="h-5 w-5" />
          </div>
          <div>
            <div className="text-xs text-ink-muted">سفارش‌های فروشگاه</div>
            <div className="text-xl font-black text-ink tabular-nums">{orders.length}</div>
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
            {orders.map((o) => (
              <div key={o.orderId} className="flex flex-wrap items-center justify-between gap-3 py-3.5">
                <div>
                  <div className="text-sm font-bold text-ink tabular-nums">{o.orderNumber}</div>
                  <div className="text-xs text-ink-muted">{formatPersianDate(o.orderDate)}</div>
                </div>
                <div className="flex items-center gap-3">
                  <span className="text-sm font-extrabold text-ink tabular-nums">{formatToman(o.totalAmount)}</span>
                  <span className="badge bg-surface-subtle text-ink">{ORDER_STATUS_LABELS[o.status] || o.status}</span>
                </div>
              </div>
            ))}
          </div>
        )}
      </div>
    </div>
  );
}
