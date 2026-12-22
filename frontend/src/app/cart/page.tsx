"use client";

import Link from "next/link";
import { ShoppingBag, Trash2 } from "lucide-react";
import { useApp } from "@/components/AppProvider";
import { apiRequest } from "@/lib/client-api";
import { formatToman } from "@/lib/money";

export default function CartPage() {
  const { cart, settings, refreshCart } = useApp();

  const updateQty = async (cartItemId: number, quantity: number) => {
    if (quantity <= 0) {
      await apiRequest(`/api/v1/carts/items/${cartItemId}`, { method: "DELETE" });
    } else {
      await apiRequest(`/api/v1/carts/items/${cartItemId}`, {
        method: "PUT",
        body: JSON.stringify({ quantity })
      });
    }
    await refreshCart();
  };

  const threshold = settings.freeShippingThresholdRial || 0;
  const subTotal = cart?.totalAmount || 0;
  const remaining = Math.max(0, threshold - subTotal);
  const pct = threshold > 0 ? Math.min(100, Math.round((subTotal / threshold) * 100)) : 0;

  if (!cart || cart.items.length === 0) {
    return (
      <div className="mx-auto max-w-2xl px-4 py-20 text-center">
        <div className="card p-10">
          <ShoppingBag className="mx-auto h-12 w-12 text-ink-faint" />
          <h1 className="mt-4 text-xl font-extrabold text-ink">سبد خرید شما خالی است</h1>
          <p className="mt-2 text-sm text-ink-muted">می‌توانید از پوشاک موجود یا سرویس خرید با لینک از ترکیه سفارش دهید.</p>
          <div className="mt-6 flex justify-center gap-3">
            <Link href="/products" className="btn-primary">مشاهدهٔ فروشگاه</Link>
            {settings.enableProxyOrders && <Link href="/turkey" className="btn-secondary">خرید از ترکیه</Link>}
          </div>
        </div>
      </div>
    );
  }

  return (
    <div className="mx-auto max-w-6xl px-4 py-10">
      <h1 className="mb-6 text-2xl font-black text-ink">سبد خرید</h1>

      {threshold > 0 && (
        <div className="card mb-6 p-4">
          <div className="mb-2 text-xs font-semibold text-ink">
            {remaining > 0
              ? `${formatToman(remaining)} دیگر تا ارسال رایگان سفارش`
              : "تبریک! سفارش شما شامل ارسال رایگان می‌شود."}
          </div>
          <div className="h-2 overflow-hidden rounded-full bg-surface-subtle">
            <div className="h-full bg-brand transition-all" style={{ width: `${pct}%` }} />
          </div>
        </div>
      )}

      <div className="grid gap-6 lg:grid-cols-12">
        <div className="space-y-3 lg:col-span-8">
          {cart.items.map((item) => (
            <div key={item.cartItemId} className="card flex items-center gap-4 p-4">
              <div className="h-20 w-16 shrink-0 overflow-hidden rounded-xl bg-surface-subtle">
                {item.productImageUrl ? (
                  <img src={item.productImageUrl} alt={item.productName} className="h-full w-full object-cover" />
                ) : (
                  <div className="flex h-full items-center justify-center text-ink-faint">
                    <ShoppingBag className="h-5 w-5" />
                  </div>
                )}
              </div>
              <div className="min-w-0 flex-1">
                <div className="truncate text-sm font-bold text-ink">{item.productName}</div>
                {item.variantName && <div className="mt-0.5 text-xs text-ink-muted">{item.variantName}</div>}
                <div className="mt-1 text-xs font-semibold text-brand tabular-nums">
                  {formatToman(item.unitPrice)}
                </div>
              </div>
              <div className="flex items-center gap-2">
                <button type="button" onClick={() => updateQty(item.cartItemId, item.quantity - 1)} className="flex h-8 w-8 items-center justify-center rounded-lg border border-line bg-white text-sm">−</button>
                <span className="w-6 text-center text-sm font-bold tabular-nums">{item.quantity}</span>
                <button type="button" onClick={() => updateQty(item.cartItemId, item.quantity + 1)} className="flex h-8 w-8 items-center justify-center rounded-lg border border-line bg-white text-sm">+</button>
              </div>
              <div className="hidden min-w-28 text-left text-sm font-extrabold text-ink tabular-nums sm:block">
                {formatToman(item.lineTotal)}
              </div>
              <button type="button" onClick={() => updateQty(item.cartItemId, 0)} className="rounded-lg p-2 text-ink-faint hover:bg-red-50 hover:text-red-600" aria-label="حذف">
                <Trash2 className="h-4 w-4" />
              </button>
            </div>
          ))}
        </div>

        <aside className="lg:col-span-4">
          <div className="card sticky top-28 p-6">
            <div className="flex items-center justify-between text-sm">
              <span className="text-ink-muted">جمع اقلام</span>
              <span className="font-extrabold text-ink tabular-nums">{formatToman(subTotal)}</span>
            </div>
            <p className="mt-2 text-xs text-ink-muted">هزینهٔ ارسال و تخفیف در مرحلهٔ تسویه حساب محاسبه می‌شود.</p>
            <Link href="/checkout" className="btn-primary mt-5 w-full py-3.5">ادامه و ثبت سفارش</Link>
          </div>
        </aside>
      </div>
    </div>
  );
}
