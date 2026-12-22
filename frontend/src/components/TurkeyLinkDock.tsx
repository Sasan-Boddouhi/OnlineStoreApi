"use client";

import { useRouter } from "next/navigation";
import { useState } from "react";
import { ArrowLeft, Calculator, Globe, Link2 } from "lucide-react";
import type { ExchangeRatePublic } from "@/lib/api-types";
import { formatToman } from "@/lib/money";

const POPULAR_TURKEY_STORES = [
  { name: "Trendyol", url: "https://www.trendyol.com/" },
  { name: "ZARA TR", url: "https://www.zara.com/tr/" },
  { name: "MANGO", url: "https://shop.mango.com/tr" },
  { name: "Bershka", url: "https://www.bershka.com/tr/" },
  { name: "Pull&Bear", url: "https://www.pullandbear.com/tr/" },
  { name: "LC Waikiki", url: "https://www.lcw.com/" },
  { name: "Nike TR", url: "https://www.nike.com/tr/" }
];

export function TurkeyLinkDock({ tryRate }: { tryRate?: ExchangeRatePublic }) {
  const router = useRouter();
  const [url, setUrl] = useState("");
  const [quickLira, setQuickLira] = useState("");

  const quickLiraNum = Number(quickLira);
  const quickEstimateRial =
    tryRate && quickLiraNum > 0 ? Math.round(quickLiraNum * tryRate.effectiveRateRial) : null;

  const handleGo = (e: React.FormEvent) => {
    e.preventDefault();
    const qs = new URLSearchParams();
    if (url.trim()) qs.set("url", url.trim());
    if (quickLiraNum > 0) qs.set("price", String(quickLiraNum));
    const q = qs.toString();
    router.push(q ? `/turkey?${q}` : "/turkey");
  };

  return (
    <section className="relative z-20 mx-auto -mt-8 max-w-6xl px-4">
      <div className="rounded-2xl border border-line bg-white p-5 shadow-editorial-lg sm:p-6">
        <div className="mb-4 flex flex-wrap items-center justify-between gap-2">
          <div className="flex items-center gap-2">
            <span className="flex h-8 w-8 items-center justify-center rounded-xl bg-brand-soft text-brand">
              <Globe className="h-4 w-4" />
            </span>
            <div>
              <h2 className="text-sm font-black text-ink sm:text-base">
                سفارش فوری با لینک از ترکیه (محاسبهٔ آنی به تومان)
              </h2>
              <p className="text-[11px] text-ink-muted">
                لینک محصول را بگذارید یا مبلغ را به لیر وارد کنید تا معادل تومانی و شماره کارت را دریافت کنید.
              </p>
            </div>
          </div>
          {tryRate && (
            <div className="rounded-full border border-line bg-surface-warm px-3 py-1 text-xs font-bold text-ink tabular-nums">
              نرخ هر لیر: <span className="text-brand">{formatToman(tryRate.effectiveRateRial)}</span>
            </div>
          )}
        </div>

        <form onSubmit={handleGo} className="grid gap-2.5 md:grid-cols-12">
          <div className="relative md:col-span-6">
            <Link2 className="pointer-events-none absolute right-3.5 top-1/2 h-4 w-4 -translate-y-1/2 text-ink-faint" />
            <input
              type="text"
              dir="ltr"
              value={url}
              onChange={(e) => setUrl(e.target.value)}
              placeholder="https://www.trendyol.com/... لینک محصول"
              className="input-field py-3 pl-3 pr-10 text-left placeholder:text-right"
            />
          </div>

          <div className="relative md:col-span-3">
            <Calculator className="pointer-events-none absolute right-3 top-1/2 h-4 w-4 -translate-y-1/2 text-ink-faint" />
            <input
              type="number"
              min="1"
              step="1"
              dir="ltr"
              value={quickLira}
              onChange={(e) => setQuickLira(e.target.value)}
              placeholder="مبلغ به لیر (۵۰۰)"
              className="input-field py-3 pl-9 pr-9 text-left tabular-nums placeholder:text-right"
            />
            <span className="pointer-events-none absolute left-3 top-1/2 -translate-y-1/2 text-xs font-extrabold text-ink-faint">
              ₺
            </span>
          </div>

          <button type="submit" className="btn-primary py-3 md:col-span-3">
            محاسبه و ثبت سفارش
            <ArrowLeft className="h-4 w-4" />
          </button>
        </form>

        <div className="mt-3.5 flex flex-wrap items-center justify-between gap-2 border-t border-line/70 pt-3">
          <div className="flex flex-wrap items-center gap-1.5" dir="ltr">
            {POPULAR_TURKEY_STORES.map((s) => (
              <button
                key={s.name}
                type="button"
                onClick={() => router.push(`/turkey?url=${encodeURIComponent(s.url)}`)}
                className="rounded-full border border-line bg-surface-warm px-2.5 py-1 text-[11px] font-semibold text-ink-muted transition hover:border-ink hover:text-ink"
              >
                {s.name}
              </button>
            ))}
          </div>

          {quickEstimateRial != null && (
            <div className="text-xs font-semibold text-ink tabular-nums">
              معادل تقریبی کالا:{" "}
              <strong className="font-black text-brand">{formatToman(quickEstimateRial)}</strong>{" "}
              <span className="text-[11px] text-ink-faint">(+ کارمزد و باربری در مرحله بعد)</span>
            </div>
          )}
        </div>
      </div>
    </section>
  );
}
