"use client";

import Link from "next/link";
import { Globe, Mail, MapPin, Phone, RefreshCw, RotateCcw, ShieldCheck, Truck } from "lucide-react";
import { useApp } from "./AppProvider";

export function SiteFooter() {
  const { settings } = useApp();

  return (
    <footer className="mt-24 border-t border-line bg-brand-dark text-stone-300">
      {/* Digistyle-style Service Promises Band */}
      <div className="border-b border-white/10">
        <div className="mx-auto grid max-w-7xl gap-6 px-4 py-10 sm:grid-cols-2 lg:grid-cols-4">
          <PromiseItem icon={ShieldCheck} title="ضمانت اصالت و سلامت کالا" desc="پوشاک و کفش اورجینال برندهای معتبر" />
          <PromiseItem icon={Globe} title="خرید مستقیم با لینک از ترکیه" desc="ترندیول، زارا، منگو، برشکا و تمام سایت‌ها" />
          <PromiseItem icon={RefreshCw} title="نرخ شفاف و لحظه‌ای ارز" desc="محاسبهٔ دقیق به تومان بدون هزینهٔ پنهان" />
          <PromiseItem icon={RotateCcw} title="پشتیبانی و پیگیری گام‌به‌گام" desc="از خرید در استانبول تا تحویل درب منزل" />
        </div>
      </div>

      {/* Main Footer Grid */}
      <div className="mx-auto max-w-7xl px-4 py-14">
        <div className="grid gap-10 md:grid-cols-12">
          <div className="md:col-span-5">
            <div className="flex items-center gap-3">
              <span className="flex h-10 w-10 items-center justify-center rounded-xl bg-white text-sm font-black text-ink">
                {settings.storeName.slice(0, 1)}
              </span>
              <span className="text-lg font-black text-white">{settings.storeName}</span>
            </div>
            <p className="mt-4 max-w-md text-sm leading-7 text-stone-400">
              {settings.tagline ||
                "فروشگاه تخصصی پوشاک، کفش و اکسسوری با ارسال فوری از انبار ایران به همراه سرویس اختصاصی سفارش مستقیم با لینک از فروشگاه‌های معتبر ترکیه."}
            </p>
            <div className="mt-5 flex flex-wrap gap-2 text-[11px] text-stone-400" dir="ltr">
              {["Trendyol", "ZARA TR", "MANGO", "Bershka", "Massimo Dutti", "Nike TR"].map((b) => (
                <span key={b} className="rounded-full border border-white/15 px-3 py-1">
                  {b}
                </span>
              ))}
            </div>
          </div>

          <div className="md:col-span-2">
            <div className="mb-4 text-xs font-extrabold tracking-wide text-white">خرید و فروشگاه</div>
            <ul className="space-y-2.5 text-sm text-stone-400">
              <li><Link href="/products" className="transition hover:text-white">همهٔ پوشاک و کفش</Link></li>
              <li><Link href="/products?hasDiscount=true&sort=discount" className="transition hover:text-white">پیشنهاد شگفت‌انگیز</Link></li>
              {settings.enableProxyOrders && (
                <li><Link href="/turkey" className="font-semibold text-amber-300 transition hover:text-white">سفارش با لینک ترکیه</Link></li>
              )}
              <li><Link href="/cart" className="transition hover:text-white">سبد خرید</Link></li>
            </ul>
          </div>

          <div className="md:col-span-2">
            <div className="mb-4 text-xs font-extrabold tracking-wide text-white">خدمات مشتریان</div>
            <ul className="space-y-2.5 text-sm text-stone-400">
              <li><Link href="/account" className="transition hover:text-white">حساب کاربری</Link></li>
              <li><Link href="/account/proxy-orders" className="transition hover:text-white">پیگیری سفارش ترکیه</Link></li>
              <li><Link href="/contact" className="transition hover:text-white">تماس با پشتیبانی</Link></li>
              <li><Link href="/auth" className="transition hover:text-white">ورود / ثبت‌نام</Link></li>
            </ul>
          </div>

          <div className="md:col-span-3">
            <div className="mb-4 text-xs font-extrabold tracking-wide text-white">ارتباط با ما</div>
            <ul className="space-y-3 text-sm text-stone-400">
              {settings.supportPhone && (
                <li className="flex items-center gap-2.5">
                  <Phone className="h-4 w-4 text-amber-300" />
                  <span dir="ltr" className="tabular-nums">{settings.supportPhone}</span>
                </li>
              )}
              {settings.supportEmail && (
                <li className="flex items-center gap-2.5">
                  <Mail className="h-4 w-4 text-amber-300" />
                  <span>{settings.supportEmail}</span>
                </li>
              )}
              {settings.address && (
                <li className="flex items-start gap-2.5">
                  <MapPin className="mt-1 h-4 w-4 shrink-0 text-amber-300" />
                  <span>{settings.address}</span>
                </li>
              )}
              <li className="flex items-center gap-2.5 text-xs text-stone-500">
                <Truck className="h-4 w-4 text-stone-500" />
                ارسال به سراسر ایران با پست پیشتاز و تیپاکس
              </li>
            </ul>
          </div>
        </div>

        <div className="mt-12 flex flex-wrap items-center justify-between gap-4 border-t border-white/10 pt-6 text-xs text-stone-500">
          <span>© {new Date().getFullYear()} {settings.storeName} — تمامی حقوق محفوظ است.</span>
          <span>تمامی مبالغ در فروشگاه بر حسب تومان نمایش داده می‌شوند.</span>
        </div>
      </div>
    </footer>
  );
}

function PromiseItem({
  icon: Icon,
  title,
  desc
}: {
  icon: React.ComponentType<{ className?: string }>;
  title: string;
  desc: string;
}) {
  return (
    <div className="flex items-center gap-3.5">
      <div className="flex h-11 w-11 shrink-0 items-center justify-center rounded-xl border border-white/10 bg-white/5 text-amber-300">
        <Icon className="h-5 w-5" />
      </div>
      <div>
        <div className="text-sm font-bold text-white">{title}</div>
        <div className="mt-0.5 text-xs text-stone-400">{desc}</div>
      </div>
    </div>
  );
}
