/**
 * Single source of truth for Rial <-> Toman conversion across the entire UI.
 * Backend stores and transacts exclusively in whole Rials (1 Toman = 10 Rial).
 */
export function rialToToman(rial: number | null | undefined): number {
  if (rial == null || Number.isNaN(rial)) return 0;
  return Math.round(rial / 10);
}

export function tomanToRial(toman: number | null | undefined): number {
  if (toman == null || Number.isNaN(toman)) return 0;
  return Math.round(toman * 10);
}

export function formatToman(rial: number | null | undefined, withUnit = true): string {
  const toman = rialToToman(rial);
  const formatted = new Intl.NumberFormat("fa-IR").format(toman);
  return withUnit ? `${formatted} تومان` : formatted;
}

export function formatNumberFa(value: number | null | undefined): string {
  if (value == null || Number.isNaN(value)) return "۰";
  return new Intl.NumberFormat("fa-IR").format(value);
}

export function formatForeign(amount: number | null | undefined, currencyCode: string): string {
  if (amount == null || Number.isNaN(amount)) return "—";
  const symbol = currencyCode.toUpperCase() === "TRY" ? "₺" : currencyCode.toUpperCase() === "USD" ? "$" : currencyCode.toUpperCase() === "EUR" ? "€" : currencyCode;
  const formatted = new Intl.NumberFormat("en-US", { minimumFractionDigits: 0, maximumFractionDigits: 2 }).format(amount);
  return `${formatted} ${symbol}`;
}

export function formatPersianDate(isoUtc: string | null | undefined, includeTime = true): string {
  if (!isoUtc) return "—";
  const date = new Date(isoUtc);
  if (Number.isNaN(date.getTime())) return "—";
  return new Intl.DateTimeFormat("fa-IR", {
    year: "numeric",
    month: "short",
    day: "numeric",
    ...(includeTime ? { hour: "2-digit", minute: "2-digit" } : {})
  }).format(date);
}

export function extractRelativeMinutes(isoUtc: string | null | undefined): string {
  if (!isoUtc) return "نامشخص";
  const diffMs = Date.now() - new Date(isoUtc).getTime();
  const minutes = Math.max(0, Math.floor(diffMs / 60000));
  if (minutes < 1) return "همین الان";
  if (minutes < 60) return `${formatNumberFa(minutes)} دقیقه پیش`;
  const hours = Math.floor(minutes / 60);
  if (hours < 24) return `${formatNumberFa(hours)} ساعت پیش`;
  return formatPersianDate(isoUtc, false);
}

export const PROXY_STATUS_META: Record<string, { label: string; color: string; step: number }> = {
  AwaitingPayment: { label: "در انتظار واریز", color: "bg-amber-50 text-amber-800 border border-amber-200", step: 1 },
  ReceiptSubmitted: { label: "در انتظار تأیید فیش", color: "bg-blue-50 text-blue-800 border border-blue-200", step: 2 },
  AdjustmentRequired: { label: "نیاز به اصلاح/مابه‌التفاوت", color: "bg-orange-50 text-orange-800 border border-orange-200", step: 2 },
  PaymentConfirmed: { label: "واریز تأیید شد", color: "bg-emerald-50 text-emerald-800 border border-emerald-200", step: 3 },
  Purchasing: { label: "در حال خرید از سایت مبدأ", color: "bg-indigo-50 text-indigo-800 border border-indigo-200", step: 4 },
  PurchasedFromSource: { label: "خریداری شد", color: "bg-violet-50 text-violet-800 border border-violet-200", step: 5 },
  InTransitToIran: { label: "در مسیر به ایران", color: "bg-sky-50 text-sky-800 border border-sky-200", step: 6 },
  ArrivedInIran: { label: "رسیده به انبار ایران", color: "bg-cyan-50 text-cyan-800 border border-cyan-200", step: 7 },
  ShippedDomestic: { label: "ارسال داخلی", color: "bg-teal-50 text-teal-800 border border-teal-200", step: 8 },
  Delivered: { label: "تحویل شده", color: "bg-emerald-100 text-emerald-900 border border-emerald-300", step: 9 },
  Rejected: { label: "رد شده", color: "bg-red-50 text-red-700 border border-red-200", step: 0 },
  Cancelled: { label: "لغو شده", color: "bg-stone-100 text-stone-700 border border-stone-200", step: 0 },
  Refunded: { label: "وجه برگشت داده شد", color: "bg-rose-50 text-rose-800 border border-rose-200", step: 0 }
};

export const ORDER_STATUS_LABELS: Record<string, string> = {
  Pending: "در انتظار پرداخت/تأیید",
  Processing: "در حال پردازش",
  Shipped: "ارسال شده",
  Delivered: "تحویل شده",
  Cancelled: "لغو شده",
  Returned: "مرجوع شده"
};
