"use client";

import Link from "next/link";
import { useEffect, useRef, useState } from "react";
import { ArrowLeft, ChevronLeft, ChevronRight, Flame } from "lucide-react";
import type { ProductSummary } from "@/lib/api-types";
import { formatNumberFa } from "@/lib/money";
import { ProductCard } from "./ProductCard";

export function FlashSaleSection({ products }: { products: ProductSummary[] }) {
  const railRef = useRef<HTMLDivElement>(null);
  const [timeLeft, setTimeLeft] = useState({ h: 11, m: 42, s: 18 });

  useEffect(() => {
    const update = () => {
      const now = new Date();
      const midnight = new Date(now);
      midnight.setHours(23, 59, 59, 999);
      const diff = Math.max(0, Math.floor((midnight.getTime() - now.getTime()) / 1000));
      setTimeLeft({
        h: Math.floor(diff / 3600),
        m: Math.floor((diff % 3600) / 60),
        s: diff % 60
      });
    };
    update();
    const id = setInterval(update, 1000);
    return () => clearInterval(id);
  }, []);

  if (products.length === 0) return null;

  const scrollRail = (dir: "left" | "right") => {
    if (!railRef.current) return;
    const amount = dir === "left" ? -320 : 320;
    railRef.current.scrollBy({ left: amount, behavior: "smooth" });
  };

  const pad = (n: number) => formatNumberFa(n).padStart(2, "۰");

  return (
    <section className="mx-auto mt-16 max-w-7xl px-4">
      <div className="relative overflow-hidden rounded-3xl bg-gradient-to-l from-brand via-brand to-[#6E1222] p-5 sm:p-7">
        <div className="grid items-stretch gap-5 lg:grid-cols-12">
          {/* Iconic Digistyle Countdown Anchor */}
          <div className="flex flex-col justify-between text-white lg:col-span-3">
            <div>
              <div className="inline-flex items-center gap-1.5 rounded-full bg-white/15 px-3 py-1 text-xs font-bold text-amber-200">
                <Flame className="h-3.5 w-3.5" />
                پیشنهاد شگفت‌انگیز امروز
              </div>
              <h2 className="mt-4 text-2xl font-black leading-snug sm:text-3xl">
                شگفت‌انگیزهای فصل با تخفیف ویژه
              </h2>
              <p className="mt-2 text-xs leading-6 text-white/80">
                تعداد محدود، ارسال فوری از انبار ایران با ضمانت اصالت.
              </p>
            </div>

            <div className="mt-6">
              <div className="mb-2 text-[11px] font-semibold text-white/75">زمان باقی‌مانده تا پایان تخفیف:</div>
              <div className="flex items-center gap-1.5 tabular-nums" dir="ltr">
                <TimerBox val={pad(timeLeft.h)} />
                <span className="font-black text-white/60">:</span>
                <TimerBox val={pad(timeLeft.m)} />
                <span className="font-black text-white/60">:</span>
                <TimerBox val={pad(timeLeft.s)} />
              </div>

              <div className="mt-5 flex items-center justify-between">
                <Link
                  href="/products?hasDiscount=true&sort=discount"
                  className="inline-flex items-center gap-1.5 text-xs font-extrabold text-white transition hover:text-amber-200"
                >
                  مشاهدهٔ همه
                  <ArrowLeft className="h-3.5 w-3.5" />
                </Link>
                <div className="hidden gap-1.5 sm:flex">
                  <button
                    type="button"
                    onClick={() => scrollRail("right")}
                    className="flex h-8 w-8 items-center justify-center rounded-full bg-white/15 text-white transition hover:bg-white/25"
                    aria-label="قبلی"
                  >
                    <ChevronRight className="h-4 w-4" />
                  </button>
                  <button
                    type="button"
                    onClick={() => scrollRail("left")}
                    className="flex h-8 w-8 items-center justify-center rounded-full bg-white/15 text-white transition hover:bg-white/25"
                    aria-label="بعدی"
                  >
                    <ChevronLeft className="h-4 w-4" />
                  </button>
                </div>
              </div>
            </div>
          </div>

          {/* Scrollable Product Rail */}
          <div className="lg:col-span-9">
            <div ref={railRef} className="no-scrollbar flex gap-3.5 overflow-x-auto pb-1">
              {products.map((p) => (
                <div key={p.productId} className="w-[215px] shrink-0 sm:w-[235px]">
                  <ProductCard product={p} />
                </div>
              ))}
            </div>
          </div>
        </div>
      </div>
    </section>
  );
}

function TimerBox({ val }: { val: string }) {
  return (
    <span className="flex h-10 min-w-10 items-center justify-center rounded-xl bg-white px-2 text-base font-black text-brand shadow-sm">
      {val}
    </span>
  );
}
