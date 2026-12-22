"use client";

import Link from "next/link";
import { Mail, MapPin, Phone, ShieldCheck, Truck, RefreshCw } from "lucide-react";
import { useApp } from "./AppProvider";

export function SiteFooter() {
  const { settings } = useApp();

  return (
    <footer className="mt-20 border-t border-line bg-brand-dark text-stone-300">
      <div className="mx-auto max-w-7xl px-4 py-14">
        {/* Trust strip */}
        <div className="mb-12 grid gap-4 border-b border-white/10 pb-10 sm:grid-cols-3">
          <div className="flex items-center gap-3">
            <div className="flex h-11 w-11 items-center justify-center rounded-xl bg-white/10 text-amber-300">
              <ShieldCheck className="h-5 w-5" />
            </div>
            <div>
              <div className="text-sm font-bold text-white">تضمین اصالت کالا</div>
              <div className="text-xs text-stone-400">خرید مستقیم از فروشگاه‌های معتبر ترکیه</div>
            </div>
          </div>
          <div className="flex items-center gap-3">
            <div className="flex h-11 w-11 items-center justify-center rounded-xl bg-white/10 text-amber-300">
              <RefreshCw className="h-5 w-5" />
            </div>
            <div>
              <div className="text-sm font-bold text-white">محاسبهٔ شفاف و لحظه‌ای</div>
              <div className="text-xs text-stone-400">نرخ روز لیر و دلار، بدون هزینه‌های پنهان</div>
            </div>
          </div>
          <div className="flex items-center gap-3">
            <div className="flex h-11 w-11 items-center justify-center rounded-xl bg-white/10 text-amber-300">
              <Truck className="h-5 w-5" />
            </div>
            <div>
              <div className="text-sm font-bold text-white">رهگیری گام‌به‌گام تا تحویل</div>
              <div className="text-xs text-stone-400">از ثبت سفارش در ترکیه تا پست درب منزل</div>
            </div>
          </div>
        </div>

        <div className="grid gap-10 md:grid-cols-4">
          <div className="md:col-span-2">
            <div className="mb-3 text-lg font-extrabold text-white">{settings.storeName}</div>
            <p className="max-w-md text-sm leading-7 text-stone-400">
              {settings.tagline ||
                "فروشگاه تخصصی پوشاک، کفش و اکسسوری به همراه سرویس سفارش مستقیم با لینک از ترندیول، زارا، منگو و برندهای معتبر ترکیه."}
            </p>
          </div>

          <div>
            <div className="mb-4 text-sm font-bold text-white">دسترسی سریع</div>
            <ul className="space-y-2.5 text-sm">
              <li><Link href="/products" className="hover:text-white">محصولات موجود</Link></li>
              {settings.enableProxyOrders && (
                <li><Link href="/turkey" className="hover:text-white">سفارش با لینک از ترکیه</Link></li>
              )}
              <li><Link href="/account/proxy-orders" className="hover:text-white">پیگیری سفارش‌های خارجی</Link></li>
              <li><Link href="/contact" className="hover:text-white">تماس و پشتیبانی</Link></li>
            </ul>
          </div>

          <div>
            <div className="mb-4 text-sm font-bold text-white">اطلاعات تماس</div>
            <ul className="space-y-2.5 text-sm text-stone-400">
              {settings.supportPhone && (
                <li className="flex items-center gap-2"><Phone className="h-4 w-4 text-amber-300" /> {settings.supportPhone}</li>
              )}
              {settings.supportEmail && (
                <li className="flex items-center gap-2"><Mail className="h-4 w-4 text-amber-300" /> {settings.supportEmail}</li>
              )}
              {settings.address && (
                <li className="flex items-start gap-2"><MapPin className="mt-1 h-4 w-4 shrink-0 text-amber-300" /> {settings.address}</li>
              )}
              {!settings.supportPhone && !settings.supportEmail && (
                <li>پاسخ‌گویی از طریق بخش تماس با ما</li>
              )}
            </ul>
          </div>
        </div>

        <div className="mt-12 flex flex-wrap items-center justify-between gap-4 border-t border-white/10 pt-6 text-xs text-stone-500">
          <span>© {new Date().getFullYear()} {settings.storeName} — تمامی حقوق محفوظ است.</span>
          <span>تمامی مبالغ نمایش‌داده‌شده بر حسب تومان است.</span>
        </div>
      </div>
    </footer>
  );
}
