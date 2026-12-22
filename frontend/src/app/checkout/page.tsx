"use client";

import { useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import Link from "next/link";
import { Loader2 } from "lucide-react";
import { useApp } from "@/components/AppProvider";
import { apiRequest, ApiError } from "@/lib/client-api";
import { formatToman } from "@/lib/money";
import type { OrderSummary } from "@/lib/api-types";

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
  const { user, settings, refreshCart } = useApp();

  const [shippingFullName, setShippingFullName] = useState("");
  const [shippingPhoneNumber, setShippingPhoneNumber] = useState("");
  const [shippingProvince, setShippingProvince] = useState("تهران");
  const [shippingCity, setShippingCity] = useState("تهران");
  const [shippingAddress, setShippingAddress] = useState("");
  const [couponCode, setCouponCode] = useState("");
  const [useWalletBalance, setUseWalletBalance] = useState(false);
  const [paymentMethod, setPaymentMethod] = useState<"BankTransfer" | "OnlineGateway" | "CashOnDelivery" | "Wallet">(
    settings.enableBankTransfer ? "BankTransfer" : "OnlineGateway"
  );
  const [quote, setQuote] = useState<QuoteResult | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (user) {
      if (!shippingFullName) setShippingFullName(`${user.firstName || ""} ${user.lastName || ""}`.trim());
      if (!shippingPhoneNumber) setShippingPhoneNumber(user.phoneNumber || "");
    }
  }, [user, shippingFullName, shippingPhoneNumber]);

  useEffect(() => {
    if (!user) return;
    const t = setTimeout(async () => {
      try {
        const res = await apiRequest<QuoteResult>("/api/v1/carts/quote", {
          method: "POST",
          body: JSON.stringify({
            couponCode: couponCode.trim() || null,
            useWalletBalance,
            paymentMethod
          })
        });
        setQuote(res);
      } catch {
        setQuote(null);
      }
    }, 300);
    return () => clearTimeout(t);
  }, [user, couponCode, useWalletBalance, paymentMethod]);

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

  const handleCheckout = async (e: React.FormEvent) => {
    e.preventDefault();
    setLoading(true);
    setError(null);
    try {
      const order = await apiRequest<OrderSummary>("/api/v1/carts/checkout", {
        method: "POST",
        body: JSON.stringify({
          shippingFullName,
          shippingPhoneNumber,
          shippingProvince,
          shippingCity,
          shippingAddress,
          couponCode: couponCode.trim() || null,
          useWalletBalance,
          paymentMethod
        })
      });
      await refreshCart();
      router.push(`/account?newOrder=${order.orderNumber}`);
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
              <input required dir="ltr" placeholder="شماره موبایل" value={shippingPhoneNumber} onChange={(e) => setShippingPhoneNumber(e.target.value)} className="input-field text-left" />
              <input placeholder="استان" value={shippingProvince} onChange={(e) => setShippingProvince(e.target.value)} className="input-field" />
              <input placeholder="شهر" value={shippingCity} onChange={(e) => setShippingCity(e.target.value)} className="input-field" />
              <textarea required rows={2} placeholder="نشانی کامل" value={shippingAddress} onChange={(e) => setShippingAddress(e.target.value)} className="input-field sm:col-span-2" />
            </div>
          </div>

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
              <div className="rounded-xl border border-amber-200 bg-amber-50 p-3 text-xs leading-6 text-amber-900">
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
            {quote && (
              <>
                <div className="flex justify-between"><span className="text-ink-muted">جمع اقلام</span><span className="tabular-nums">{formatToman(quote.itemsTotal)}</span></div>
                {quote.discountAmount > 0 && <div className="flex justify-between text-emerald-700"><span>تخفیف</span><span className="tabular-nums">− {formatToman(quote.discountAmount)}</span></div>}
                <div className="flex justify-between"><span className="text-ink-muted">هزینه ارسال</span><span className="tabular-nums">{formatToman(quote.shippingTotal)}</span></div>
                {quote.walletDeductionRial > 0 && <div className="flex justify-between text-brand"><span>کسر از کیف پول</span><span className="tabular-nums">− {formatToman(quote.walletDeductionRial)}</span></div>}
                <div className="border-t border-line pt-3 flex justify-between font-black text-base">
                  <span>قابل پرداخت</span>
                  <span className="text-brand tabular-nums">{formatToman(quote.gatewayPayableRial)}</span>
                </div>
              </>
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
