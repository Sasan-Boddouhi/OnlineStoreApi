"use client";

import { useEffect, useRef, useState } from "react";
import { useRouter } from "next/navigation";
import Link from "next/link";
import { Loader2, ShoppingBag, Truck } from "lucide-react";
import { useApp } from "@/components/AppProvider";
import { apiRequest, ApiError } from "@/lib/client-api";
import { formatNumberFa, formatToman } from "@/lib/money";
import type { OrderSummary, ShippingMethod } from "@/lib/api-types";

interface QuoteResult {
  itemsTotal: number;
  discountAmount: number;
  shippingTotal: number;
  payableTotal: number;
  walletDeductionRial: number;
  gatewayPayableRial: number;
}

export default function CheckoutPage() {
  const router = useRouter();
  const { user, cart, settings, refreshCart } = useApp();

  const [shippingFullName, setShippingFullName] = useState("");
  const [shippingPhoneNumber, setShippingPhoneNumber] = useState("");
  const [shippingProvince, setShippingProvince] = useState("تهران");
  const [shippingCity, setShippingCity] = useState("تهران");
  const [shippingAddress, setShippingAddress] = useState("");
  const [shippingPostalCode, setShippingPostalCode] = useState("");
  const [couponCode, setCouponCode] = useState("");
  const [useWalletBalance, setUseWalletBalance] = useState(false);
  const [paymentMethod, setPaymentMethod] = useState<"BankTransfer" | "OnlineGateway" | "CashOnDelivery" | "Wallet">(
    settings.enableBankTransfer ? "BankTransfer" : "OnlineGateway"
  );
  const [shippingMethods, setShippingMethods] = useState<ShippingMethod[]>([]);
  const [shippingMethodId, setShippingMethodId] = useState<number | null>(null);

  const [quote, setQuote] = useState<QuoteResult | null>(null);
  const [quoteError, setQuoteError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const idempotencyKeyRef = useRef<string>(
    typeof crypto !== "undefined" && "randomUUID" in crypto
      ? crypto.randomUUID()
      : `chk-${Date.now()}-${Math.random().toString(36).slice(2)}`
  );

  useEffect(() => {
    if (user) {
      const displayName = (user.fullName || `${user.firstName || ""} ${user.lastName || ""}`).trim();
      if (!shippingFullName && displayName) setShippingFullName(displayName);
      if (!shippingPhoneNumber) setShippingPhoneNumber(user.phoneNumber || "");
    }
  }, [user, shippingFullName, shippingPhoneNumber]);

  useEffect(() => {
    void apiRequest<ShippingMethod[]>("/api/v1/shipping-methods")
      .then((list) => {
        const active = (list || []).filter((m) => m.isActive);
        setShippingMethods(active);
        if (active.length > 0 && shippingMethodId === null) {
          setShippingMethodId(active[0].shippingMethodId);
        }
      })
      .catch(() => {});
  }, [shippingMethodId]);

  useEffect(() => {
    if (!user || !cart || cart.items.length === 0) return;
    const t = setTimeout(async () => {
      setQuoteError(null);
      try {
        const res = await apiRequest<QuoteResult>("/api/v1/carts/quote", {
          method: "POST",
          body: JSON.stringify({
            couponCode: couponCode.trim() || null,
            shippingMethodId,
            useWalletBalance,
            paymentMethod
          })
        });
        setQuote(res);
      } catch (err) {
        setQuote(null);
        setQuoteError(err instanceof ApiError ? err.message : null);
      }
    }, 280);
    return () => clearTimeout(t);
  }, [user, cart, couponCode, shippingMethodId, useWalletBalance, paymentMethod]);

  if (!user) {
    return (
      <div className="mx-auto max-w-md px-4 py-20 text-center">
        <div className="card p-8">
          <h1 className="text-lg font-extrabold text-ink">برای نهایی کردن سفارش وارد شوید</h1>
          <Link href="/auth?next=/checkout" className="btn-primary mt-5 w-full">ورود / ثبت‌نام</Link>
        </div>
      </div>
    );
  }

  if (cart && cart.items.length === 0) {
    return (
      <div className="mx-auto max-w-md px-4 py-20 text-center">
        <div className="card p-8">
          <ShoppingBag className="mx-auto h-10 w-10 text-ink-faint" />
          <h1 className="mt-3 text-lg font-extrabold text-ink">سبد خرید شما خالی است</h1>
          <Link href="/products" className="btn-primary mt-5 w-full">مشاهدهٔ فروشگاه</Link>
        </div>
      </div>
    );
  }

  const handleCheckout = async (e: React.FormEvent) => {
    e.preventDefault();
    setLoading(true);
    setError(null);
    try {
      const order = await apiRequest<OrderSummary>("/api/v1/carts/checkout", {
        method: "POST",
        headers: { "Idempotency-Key": idempotencyKeyRef.current },
        body: JSON.stringify({
          shippingFullName: shippingFullName.trim(),
          shippingPhoneNumber: shippingPhoneNumber.trim(),
          shippingProvince: shippingProvince.trim() || null,
          shippingCity: shippingCity.trim() || null,
          shippingAddress: shippingAddress.trim(),
          shippingPostalCode: shippingPostalCode.trim() || null,
          shippingMethodId,
          couponCode: couponCode.trim() || null,
          useWalletBalance,
          paymentMethod
        })
      });
      await refreshCart();
      router.push(`/account?newOrder=${encodeURIComponent(order.orderNumber)}`);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "ثبت سفارش انجام نشد.");
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="mx-auto max-w-6xl px-4 py-10">
      <h1 className="mb-6 text-2xl font-black text-ink">تکمیل خرید و ارسال</h1>
      <form onSubmit={handleCheckout} className="grid gap-6 lg:grid-cols-12">
        <div className="space-y-6 lg:col-span-8">
          <div className="card space-y-4 p-6">
            <h2 className="text-base font-extrabold text-ink">نشانی تحویل</h2>
            <div className="grid gap-4 sm:grid-cols-2">
              <input required placeholder="نام گیرنده" value={shippingFullName} onChange={(e) => setShippingFullName(e.target.value)} className="input-field" />
              <input required dir="ltr" placeholder="شماره موبایل" value={shippingPhoneNumber} onChange={(e) => setShippingPhoneNumber(e.target.value)} className="input-field text-left tabular-nums" />
              <input placeholder="استان" value={shippingProvince} onChange={(e) => setShippingProvince(e.target.value)} className="input-field" />
              <input placeholder="شهر" value={shippingCity} onChange={(e) => setShippingCity(e.target.value)} className="input-field" />
              <textarea required rows={2} placeholder="نشانی کامل" value={shippingAddress} onChange={(e) => setShippingAddress(e.target.value)} className="input-field sm:col-span-2" />
              <input dir="ltr" placeholder="کد پستی (اختیاری)" value={shippingPostalCode} onChange={(e) => setShippingPostalCode(e.target.value)} className="input-field text-left tabular-nums" />
            </div>
          </div>

          {shippingMethods.length > 0 && (
            <div className="card space-y-3 p-6">
              <h2 className="flex items-center gap-2 text-base font-extrabold text-ink">
                <Truck className="h-4 w-4 text-brand" />
                روش ارسال
              </h2>
              <div className="grid gap-2.5 sm:grid-cols-2">
                {shippingMethods.map((m) => {
                  const selected = shippingMethodId === m.shippingMethodId;
                  return (
                    <label
                      key={m.shippingMethodId}
                      className={`flex cursor-pointer items-center justify-between gap-2 rounded-xl border p-3.5 text-xs transition ${
                        selected ? "border-brand bg-brand-soft font-bold text-brand" : "border-line hover:border-ink/40"
                      }`}
                    >
                      <span className="flex items-center gap-2">
                        <input
                          type="radio"
                          checked={selected}
                          onChange={() => setShippingMethodId(m.shippingMethodId)}
                        />
                        <span>
                          <span className="block text-sm">{m.name}</span>
                          <span className="text-[11px] font-normal text-ink-muted">
                            {m.carrierName} · حدود {formatNumberFa(m.estimatedDays)} روز کاری
                          </span>
                        </span>
                      </span>
                      <span className="font-extrabold tabular-nums">
                        {m.baseCost > 0 ? formatToman(m.baseCost) : "رایگان"}
                      </span>
                    </label>
                  );
                })}
              </div>
            </div>
          )}

          <div className="card space-y-4 p-6">
            <h2 className="text-base font-extrabold text-ink">روش پرداخت</h2>
            <div className="grid gap-2 sm:grid-cols-2">
              {settings.enableBankTransfer && (
                <label className={`flex cursor-pointer items-center gap-2 rounded-xl border p-3.5 text-sm ${paymentMethod === "BankTransfer" ? "border-brand bg-brand-soft font-bold text-brand" : "border-line"}`}>
                  <input type="radio" checked={paymentMethod === "BankTransfer"} onChange={() => setPaymentMethod("BankTransfer")} />
                  کارت‌به‌کارت با تأیید فیش
                </label>
              )}
              <label className={`flex cursor-pointer items-center gap-2 rounded-xl border p-3.5 text-sm ${paymentMethod === "OnlineGateway" ? "border-brand bg-brand-soft font-bold text-brand" : "border-line"}`}>
                <input type="radio" checked={paymentMethod === "OnlineGateway"} onChange={() => setPaymentMethod("OnlineGateway")} />
                درگاه پرداخت اینترنتی
              </label>
              {settings.enableCod && (
                <label className={`flex cursor-pointer items-center gap-2 rounded-xl border p-3.5 text-sm ${paymentMethod === "CashOnDelivery" ? "border-brand bg-brand-soft font-bold text-brand" : "border-line"}`}>
                  <input type="radio" checked={paymentMethod === "CashOnDelivery"} onChange={() => setPaymentMethod("CashOnDelivery")} />
                  پرداخت در محل
                </label>
              )}
              <label className={`flex cursor-pointer items-center gap-2 rounded-xl border p-3.5 text-sm ${paymentMethod === "Wallet" ? "border-brand bg-brand-soft font-bold text-brand" : "border-line"}`}>
                <input type="radio" checked={paymentMethod === "Wallet"} onChange={() => setPaymentMethod("Wallet")} />
                پرداخت از کیف پول
              </label>
            </div>

            {paymentMethod === "BankTransfer" && settings.bankTransferInstructions && (
              <div className="whitespace-pre-line rounded-xl border border-amber-200 bg-amber-50 p-3.5 text-xs leading-6 text-amber-900">
                {settings.bankTransferInstructions}
              </div>
            )}

            <div className="flex flex-wrap items-center gap-3 pt-2">
              <input placeholder="کد تخفیف (اختیاری)" value={couponCode} onChange={(e) => setCouponCode(e.target.value)} className="input-field max-w-xs" dir="ltr" />
              <label className="flex cursor-pointer items-center gap-2 text-xs font-semibold">
                <input type="checkbox" checked={useWalletBalance} onChange={(e) => setUseWalletBalance(e.target.checked)} className="h-4 w-4 accent-brand" />
                استفاده از موجودی کیف پول
              </label>
            </div>
          </div>
        </div>

        <aside className="lg:col-span-4">
          <div className="card sticky top-28 space-y-3 p-6 text-sm">
            <h3 className="text-base font-extrabold text-ink">صورت‌حساب</h3>
            {quote ? (
              <>
                <div className="flex justify-between"><span className="text-ink-muted">جمع اقلام</span><span className="tabular-nums">{formatToman(quote.itemsTotal)}</span></div>
                {quote.discountAmount > 0 && <div className="flex justify-between text-emerald-700"><span>تخفیف</span><span className="tabular-nums">− {formatToman(quote.discountAmount)}</span></div>}
                <div className="flex justify-between"><span className="text-ink-muted">هزینه ارسال</span><span className="tabular-nums">{quote.shippingTotal > 0 ? formatToman(quote.shippingTotal) : "رایگان"}</span></div>
                {quote.walletDeductionRial > 0 && <div className="flex justify-between text-brand"><span>کسر از کیف پول</span><span className="tabular-nums">− {formatToman(quote.walletDeductionRial)}</span></div>}
                <div className="flex justify-between border-t border-line pt-3 text-base font-black">
                  <span>قابل پرداخت</span>
                  <span className="text-brand tabular-nums">{formatToman(quote.gatewayPayableRial)}</span>
                </div>
              </>
            ) : quoteError ? (
              <div className="rounded-xl bg-amber-50 p-3 text-xs text-amber-800">{quoteError}</div>
            ) : (
              <div className="text-xs text-ink-muted">در حال محاسبهٔ صورت‌حساب...</div>
            )}
            {error && <div className="rounded-xl bg-red-50 p-3 text-xs text-red-700">{error}</div>}
            <button type="submit" disabled={loading} className="btn-primary w-full py-3.5">
              {loading ? <Loader2 className="h-4 w-4 animate-spin" /> : null}
              ثبت نهایی سفارش
            </button>
          </div>
        </aside>
      </form>
    </div>
  );
}
