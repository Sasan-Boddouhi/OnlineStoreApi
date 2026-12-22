"use client";

import Link from "next/link";
import { useState } from "react";
import { ArrowLeft, Minus, Plus, ShoppingBag, Trash2, Truck, X } from "lucide-react";
import { apiRequest } from "@/lib/client-api";
import { formatNumberFa, formatToman } from "@/lib/money";
import { useApp } from "./AppProvider";

export function CartDrawer() {
  const { cart, cartDrawerOpen, closeCartDrawer, refreshCart, settings, showToast } = useApp();
  const [busyId, setBusyId] = useState<number | null>(null);

  if (!cartDrawerOpen) return null;

  const items = cart?.items || [];
  const subTotal = cart?.totalAmount || 0;
  const threshold = settings.freeShippingThresholdRial || 0;
  const remaining = threshold > 0 ? Math.max(0, threshold - subTotal) : 0;
  const progress = threshold > 0 ? Math.min(100, Math.round((subTotal / threshold) * 100)) : 0;

  const updateQty = async (cartItemId: number, quantity: number) => {
    setBusyId(cartItemId);
    try {
      if (quantity <= 0) {
        await apiRequest(`/api/v1/carts/items/${cartItemId}`, { method: "DELETE" });
      } else {
        await apiRequest(`/api/v1/carts/items/${cartItemId}`, {
          method: "PUT",
          body: JSON.stringify({ quantity })
        });
      }
      await refreshCart();
    } catch {
      showToast("به‌روزرسانی سبد انجام نشد.", "err");
    } finally {
      setBusyId(null);
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex justify-end bg-black/45 backdrop-blur-[2px] animate-fade-in">
      <div className="flex-1" onClick={closeCartDrawer} />
      <aside className="animate-slide-in-left flex h-full w-full max-w-md flex-col bg-white shadow-2xl">
        {/* Header */}
        <div className="flex items-center justify-between border-b border-line px-6 py-4">
          <div className="flex items-center gap-2.5">
            <ShoppingBag className="h-5 w-5 text-ink" />
            <h2 className="text-base font-extrabold text-ink">سبد خرید شما</h2>
            <span className="rounded-full bg-surface-subtle px-2.5 py-0.5 text-xs font-bold text-ink-muted tabular-nums">
              {formatNumberFa(cart?.totalItems || 0)} کالا
            </span>
          </div>
          <button
            type="button"
            onClick={closeCartDrawer}
            className="rounded-lg p-1.5 text-ink-muted transition hover:bg-surface-subtle hover:text-ink"
            aria-label="بستن سبد"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        {/* Free shipping progress */}
        {threshold > 0 && items.length > 0 && (
          <div className="border-b border-line bg-surface-warm px-6 py-3">
            <div className="flex items-center justify-between text-xs">
              <span className="flex items-center gap-1.5 font-semibold text-ink">
                <Truck className="h-4 w-4 text-brand" />
                {remaining === 0 ? "ارسال رایگان برای سفارش شما فعال شد!" : `${formatToman(remaining)} تا ارسال رایگان`}
              </span>
              <span className="text-[11px] font-bold text-ink-muted tabular-nums">{formatNumberFa(progress)}٪</span>
            </div>
            <div className="mt-2 h-1.5 w-full overflow-hidden rounded-full bg-line">
              <div className="h-full rounded-full bg-brand transition-all duration-300" style={{ width: `${progress}%` }} />
            </div>
          </div>
        )}

        {/* Items */}
        <div className="flex-1 overflow-y-auto px-6 py-4">
          {items.length === 0 ? (
            <div className="flex h-full flex-col items-center justify-center text-center">
              <div className="flex h-16 w-16 items-center justify-center rounded-full bg-surface-subtle text-ink-faint">
                <ShoppingBag className="h-7 w-7 stroke-[1.5]" />
              </div>
              <p className="mt-4 text-sm font-bold text-ink">سبد خرید شما خالی است</p>
              <p className="mt-1 max-w-xs text-xs leading-6 text-ink-muted">
                از کالکشن پوشاک و کفش موجود انتخاب کنید یا لینک محصول موردنظرتان را از ترکیه ارسال کنید.
              </p>
              <div className="mt-6 flex flex-wrap justify-center gap-2">
                <Link href="/products" onClick={closeCartDrawer} className="btn-dark py-2.5 text-xs">
                  مشاهدهٔ فروشگاه
                </Link>
                {settings.enableProxyOrders && (
                  <Link href="/turkey" onClick={closeCartDrawer} className="btn-secondary py-2.5 text-xs">
                    خرید از ترکیه
                  </Link>
                )}
              </div>
            </div>
          ) : (
            <div className="divide-y divide-line">
              {items.map((item) => (
                <div key={item.cartItemId} className="flex gap-3.5 py-4 first:pt-0">
                  <div className="h-24 w-[72px] shrink-0 overflow-hidden rounded-xl bg-surface-subtle">
                    {item.productImageUrl ? (
                      <img src={item.productImageUrl} alt={item.productName} className="h-full w-full object-cover" />
                    ) : (
                      <div className="flex h-full w-full items-center justify-center text-ink-faint">
                        <ShoppingBag className="h-5 w-5" />
                      </div>
                    )}
                  </div>
                  <div className="flex flex-1 flex-col justify-between min-w-0">
                    <div>
                      <div className="line-clamp-2 text-xs font-bold leading-5 text-ink">{item.productName}</div>
                      {item.variantName && (
                        <div className="mt-1 text-[11px] text-ink-muted">سایز / تنوع: {item.variantName}</div>
                      )}
                    </div>
                    <div className="mt-2 flex items-center justify-between gap-2">
                      <div className="inline-flex items-center rounded-lg border border-line bg-surface-warm">
                        <button
                          type="button"
                          disabled={busyId === item.cartItemId}
                          onClick={() => updateQty(item.cartItemId, item.quantity + 1)}
                          className="p-1.5 text-ink transition hover:text-brand disabled:opacity-40"
                          aria-label="افزایش"
                        >
                          <Plus className="h-3.5 w-3.5" />
                        </button>
                        <span className="min-w-7 text-center text-xs font-bold tabular-nums">
                          {formatNumberFa(item.quantity)}
                        </span>
                        <button
                          type="button"
                          disabled={busyId === item.cartItemId}
                          onClick={() => updateQty(item.cartItemId, item.quantity - 1)}
                          className="p-1.5 text-ink transition hover:text-brand disabled:opacity-40"
                          aria-label="کاهش"
                        >
                          {item.quantity === 1 ? <Trash2 className="h-3.5 w-3.5 text-red-600" /> : <Minus className="h-3.5 w-3.5" />}
                        </button>
                      </div>
                      <span className="text-xs font-extrabold text-ink tabular-nums">
                        {formatToman(item.lineTotal)}
                      </span>
                    </div>
                  </div>
                </div>
              ))}
            </div>
          )}
        </div>

        {/* Footer */}
        {items.length > 0 && (
          <div className="border-t border-line bg-surface-warm p-6">
            <div className="mb-4 flex items-baseline justify-between">
              <span className="text-sm font-semibold text-ink-muted">جمع کل سبد خرید</span>
              <span className="text-lg font-black text-ink tabular-nums">{formatToman(subTotal)}</span>
            </div>
            <div className="grid gap-2.5">
              <Link href="/checkout" onClick={closeCartDrawer} className="btn-primary w-full py-3.5">
                ادامه و تکمیل خرید
                <ArrowLeft className="h-4 w-4" />
              </Link>
              <Link href="/cart" onClick={closeCartDrawer} className="btn-secondary w-full py-2.5 text-xs">
                مشاهدهٔ صفحهٔ سبد خرید
              </Link>
            </div>
          </div>
        )}
      </aside>
    </div>
  );
}
