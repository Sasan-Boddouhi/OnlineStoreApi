"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { ArrowLeft, ChevronLeft, ChevronRight, Globe, Sparkles } from "lucide-react";
import type { ExchangeRatePublic } from "@/lib/api-types";
import { formatToman } from "@/lib/money";

interface HeroCampaignSliderProps {
  enableProxyOrders: boolean;
  tryRate?: ExchangeRatePublic;
  usdRate?: ExchangeRatePublic;
}

export function HeroCampaignSlider({
  enableProxyOrders,
  tryRate,
  usdRate
}: HeroCampaignSliderProps) {
  const [index, setIndex] = useState(0);
  const slideCount = enableProxyOrders ? 3 : 2;

  useEffect(() => {
    const id = setInterval(() => {
      setIndex((i) => (i + 1) % slideCount);
    }, 6500);
    return () => clearInterval(id);
  }, [slideCount]);

  const prev = () => setIndex((i) => (i - 1 + slideCount) % slideCount);
  const next = () => setIndex((i) => (i + 1) % slideCount);

  return (
    <section className="relative overflow-hidden bg-surface-warm">
      <div className="relative mx-auto max-w-[1440px]">
        {/* Slide 0: Editorial Apparel Lookbook */}
        {index === 0 && (
          <div className="animate-fade-in relative min-h-[430px] w-full overflow-hidden sm:min-h-[500px] lg:min-h-[540px]">
            <img
              src="/images/hero-fashion.jpg"
              alt="کالکشن پوشاک جدید"
              className="absolute inset-0 h-full w-full object-cover object-left sm:object-center"
            />
            <div className="absolute inset-0 bg-gradient-to-l from-[#F7F5F2]/95 via-[#F7F5F2]/80 to-transparent lg:via-[#F7F5F2]/65" />

            <div className="relative mx-auto flex min-h-[430px] max-w-7xl items-center px-4 py-12 sm:min-h-[500px] sm:px-10 md:px-16 lg:min-h-[540px]">
              <div className="max-w-xl">
                <span className="inline-flex items-center gap-1.5 rounded-full bg-white/90 px-3.5 py-1 text-[11px] font-bold text-brand shadow-sm">
                  <Sparkles className="h-3.5 w-3.5" />
                  کالکشن جدید پاییز و زمستان
                </span>
                <h1 className="mt-4 text-3xl font-black leading-[1.3] tracking-tight text-ink sm:text-5xl">
                  استایل مینیمال و <span className="text-brand">اورجینال</span>؛ موجود در ایران یا مستقیم از ترکیه
                </h1>
                <p className="mt-4 max-w-lg text-sm leading-7 text-ink-muted sm:text-base">
                  گزیدهٔ پالتو، بافت، کتانی و اکسسوری‌های آمادهٔ ارسال فوری به همراه سرویس اختصاصی خرید با لینک از
                  ترندیول، زارا و منگو با محاسبهٔ لحظه‌ای به تومان.
                </p>
                <div className="mt-7 flex flex-wrap items-center gap-3">
                  <Link href="/products" className="btn-dark px-7 py-3.5">
                    مشاهدهٔ کالکشن موجود
                    <ArrowLeft className="h-4 w-4" />
                  </Link>
                  {enableProxyOrders && (
                    <Link href="/turkey" className="btn-primary px-7 py-3.5">
                      <Globe className="h-4 w-4" />
                      خرید با لینک از ترکیه
                    </Link>
                  )}
                </div>
              </div>
            </div>
          </div>
        )}

        {/* Slide 1: Footwear & Leather Studio Drop */}
        {index === 1 && (
          <div className="animate-fade-in relative min-h-[430px] w-full overflow-hidden bg-gradient-to-l from-[#FAF9F7] via-[#F4F1EC] to-[#ECE7DF] sm:min-h-[500px] lg:min-h-[540px]">
            <div className="mx-auto grid min-h-[430px] max-w-7xl items-center gap-8 px-4 py-12 sm:min-h-[500px] sm:px-10 md:px-16 lg:min-h-[540px] lg:grid-cols-12">
              <div className="lg:col-span-6">
                <span className="inline-flex items-center gap-1.5 rounded-full bg-ink px-3.5 py-1 text-[11px] font-bold text-white">
                  کالکشن کفش و بوت چرم
                </span>
                <h2 className="mt-4 text-3xl font-black leading-[1.3] text-ink sm:text-5xl">
                  قدم‌های مطمئن با <span className="text-brand">کتانی و بوت‌های</span> منتخب فصل
                </h2>
                <p className="mt-4 max-w-md text-sm leading-7 text-ink-muted sm:text-base">
                  از کتانی‌های روزمره تا بوت‌های چرم چلسی با راهنمای دقیق سایزبندی EU/CM و ضمانت اصالت.
                </p>
                <div className="mt-7 flex flex-wrap gap-3">
                  <Link href="/products?q=%DA%A9%D9%81%D8%B4" className="btn-dark px-7 py-3.5">
                    خرید کفش و کتانی
                    <ArrowLeft className="h-4 w-4" />
                  </Link>
                  <Link href="/products?hasDiscount=true&sort=discount" className="btn-secondary px-6 py-3.5">
                    تخفیف‌های شگفت‌انگیز
                  </Link>
                </div>
              </div>
              <div className="grid grid-cols-2 gap-4 lg:col-span-6">
                <div className="overflow-hidden rounded-2xl bg-white p-2 shadow-editorial">
                  <img src="/images/prod-sneaker.jpg" alt="کتانی چرم" className="aspect-[3/4] w-full rounded-xl object-cover" />
                </div>
                <div className="mt-6 overflow-hidden rounded-2xl bg-white p-2 shadow-editorial">
                  <img src="/images/prod-boots.jpg" alt="بوت چرم چلسی" className="aspect-[3/4] w-full rounded-xl object-cover" />
                </div>
              </div>
            </div>
          </div>
        )}

        {/* Slide 2: Exclusive Buy-for-Me from Turkey */}
        {index === 2 && enableProxyOrders && (
          <div className="animate-fade-in relative min-h-[430px] w-full overflow-hidden bg-brand-dark text-white sm:min-h-[500px] lg:min-h-[540px]">
            <div className="absolute inset-0 bg-[radial-gradient(circle_at_20%_30%,rgba(158,27,50,0.45),transparent_55%)]" />
            <div className="relative mx-auto grid min-h-[430px] max-w-7xl items-center gap-8 px-4 py-12 sm:min-h-[500px] sm:px-10 md:px-16 lg:min-h-[540px] lg:grid-cols-12">
              <div className="lg:col-span-7">
                <span className="inline-flex items-center gap-1.5 rounded-full border border-white/20 bg-white/10 px-3.5 py-1 text-[11px] font-bold text-amber-300">
                  <Globe className="h-3.5 w-3.5" />
                  سرویس اختصاصی خرید با لینک از ترکیه
                </span>
                <h2 className="mt-4 text-3xl font-black leading-[1.3] sm:text-5xl">
                  لینک از <span className="text-amber-300">ترندیول و زارا</span>، خرید و تحویل در ایران با ما
                </h2>
                <p className="mt-4 max-w-xl text-sm leading-7 text-stone-300 sm:text-base">
                  کالای دلخواهتان را در هر سایت ترکیه‌ای پیدا کنید، قیمت تومانی دقیق را با نرخ زنده لیر ببینید،
                  کارت‌به‌کارت کنید و مرحله‌به‌مرحله تا تحویل در ایران پیگیری نمایید.
                </p>
                <div className="mt-6 flex flex-wrap items-center gap-3">
                  <Link href="/turkey" className="btn-primary px-7 py-3.5">
                    شروع محاسبهٔ قیمت به تومان
                    <ArrowLeft className="h-4 w-4" />
                  </Link>
                  {tryRate && (
                    <div className="rounded-xl border border-white/15 bg-white/10 px-4 py-2.5 text-xs tabular-nums">
                      لیر لحظه‌ای: <strong className="text-amber-300">{formatToman(tryRate.effectiveRateRial)}</strong>
                    </div>
                  )}
                  {usdRate && (
                    <div className="rounded-xl border border-white/15 bg-white/10 px-4 py-2.5 text-xs tabular-nums">
                      دلار: <strong className="text-white">{formatToman(usdRate.effectiveRateRial)}</strong>
                    </div>
                  )}
                </div>
              </div>
              <div className="hidden grid-cols-2 gap-3 lg:col-span-5 lg:grid" dir="ltr">
                {["Trendyol", "ZARA TR", "MANGO", "Bershka", "Massimo Dutti", "Nike TR"].map((brand) => (
                  <Link
                    key={brand}
                    href="/turkey"
                    className="rounded-2xl border border-white/10 bg-white/5 px-5 py-6 text-center text-lg font-black tracking-tight text-white transition hover:border-amber-300/60 hover:bg-white/10"
                  >
                    {brand}
                  </Link>
                ))}
              </div>
            </div>
          </div>
        )}

        {/* Controls — bottom-left editorial cluster (never overlaps typography or models) */}
        <div className="absolute bottom-11 left-6 z-10 hidden items-center gap-2 sm:bottom-12 md:flex">
          <button
            type="button"
            onClick={prev}
            className="flex h-9 w-9 items-center justify-center rounded-full border border-line/70 bg-white/90 text-ink shadow-sm backdrop-blur-sm transition hover:bg-white"
            aria-label="اسلاید قبلی"
          >
            <ChevronRight className="h-4 w-4" />
          </button>
          <button
            type="button"
            onClick={next}
            className="flex h-9 w-9 items-center justify-center rounded-full border border-line/70 bg-white/90 text-ink shadow-sm backdrop-blur-sm transition hover:bg-white"
            aria-label="اسلاید بعدی"
          >
            <ChevronLeft className="h-4 w-4" />
          </button>
        </div>

        {/* Pagination Dots */}
        <div className="absolute bottom-12 left-1/2 z-10 flex -translate-x-1/2 gap-2 sm:bottom-14">
          {Array.from({ length: slideCount }).map((_, i) => (
            <button
              key={i}
              type="button"
              onClick={() => setIndex(i)}
              aria-label={`اسلاید ${i + 1}`}
              className={`h-1.5 rounded-full transition-all ${
                i === index ? "w-8 bg-brand" : "w-2 bg-ink/25 hover:bg-ink/50"
              }`}
            />
          ))}
        </div>
      </div>
    </section>
  );
}
