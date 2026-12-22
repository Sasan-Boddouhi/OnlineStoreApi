"use client";

import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { useState } from "react";
import {
  Globe,
  Menu,
  Search,
  ShoppingBag,
  ShieldCheck,
  User,
  X
} from "lucide-react";
import type { ExchangeRatePublic } from "@/lib/api-types";
import { formatToman, extractRelativeMinutes } from "@/lib/money";
import { useApp } from "./AppProvider";

export function SiteHeader({ rates }: { rates: ExchangeRatePublic[] }) {
  const { settings, user, isAdmin, cart } = useApp();
  const pathname = usePathname();
  const router = useRouter();
  const [search, setSearch] = useState("");
  const [menuOpen, setMenuOpen] = useState(false);

  const tryRate = rates.find((r) => r.currencyCode === "TRY" && r.effectiveRateRial > 0);
  const usdRate = rates.find((r) => r.currencyCode === "USD" && r.effectiveRateRial > 0);

  const handleSearch = (e: React.FormEvent) => {
    e.preventDefault();
    const q = search.trim();
    router.push(q ? `/products?q=${encodeURIComponent(q)}` : "/products");
    setMenuOpen(false);
  };

  return (
    <header className="sticky top-0 z-40 border-b border-line bg-surface/95 backdrop-blur-md">
      {/* Live FX Ticker Bar */}
      {(settings.enableProxyOrders || tryRate || usdRate) && (
        <div className="bg-brand-dark text-[11px] text-stone-200 sm:text-xs">
          <div className="mx-auto flex max-w-7xl flex-wrap items-center justify-between gap-2 px-4 py-1.5">
            <div className="flex items-center gap-3 overflow-x-auto whitespace-nowrap">
              <span className="inline-flex items-center gap-1 font-semibold text-white">
                <Globe className="h-3.5 w-3.5 text-amber-300" />
                نرخ لحظه‌ای خرید از ترکیه:
              </span>
              {tryRate ? (
                <span className="tabular-nums">
                  لیر ترکیه:{" "}
                  <strong className="text-white">{formatToman(tryRate.effectiveRateRial)}</strong>
                </span>
              ) : (
                <span className="text-stone-400">نرخ لیر هنوز تنظیم نشده</span>
              )}
              {usdRate && (
                <span className="tabular-nums border-r border-white/20 pr-3">
                  دلار:{" "}
                  <strong className="text-white">{formatToman(usdRate.effectiveRateRial)}</strong>
                </span>
              )}
              {tryRate && (
                <span className="hidden text-stone-400 md:inline">
                  (به‌روزرسانی: {extractRelativeMinutes(tryRate.updatedAtUtc)})
                </span>
              )}
            </div>
            {settings.enableProxyOrders && (
              <Link
                href="/turkey"
                className="font-semibold text-amber-300 transition hover:text-white"
              >
                ثبت سفارش با لینک ترندیول / زارا ←
              </Link>
            )}
          </div>
        </div>
      )}

      {/* Main Navigation */}
      <div className="mx-auto flex max-w-7xl items-center justify-between gap-4 px-4 py-3.5">
        <div className="flex items-center gap-3">
          <button
            type="button"
            className="rounded-lg p-2 text-ink hover:bg-surface-subtle md:hidden"
            onClick={() => setMenuOpen((v) => !v)}
            aria-label="منو"
          >
            {menuOpen ? <X className="h-5 w-5" /> : <Menu className="h-5 w-5" />}
          </button>
          <Link href="/" className="flex items-center gap-2.5">
            {settings.logoUrl ? (
              <img src={settings.logoUrl} alt={settings.storeName} className="h-9 w-auto object-contain" />
            ) : (
              <span className="flex h-9 w-9 items-center justify-center rounded-xl bg-brand text-sm font-black text-white">
                {settings.storeName.slice(0, 1)}
              </span>
            )}
            <div className="leading-tight">
              <div className="text-sm font-extrabold tracking-tight text-ink sm:text-base">
                {settings.storeName}
              </div>
              <div className="hidden text-[11px] text-ink-muted sm:block">
                پوشاک و کفش + خرید مستقیم از ترکیه
              </div>
            </div>
          </Link>
        </div>

        {/* Desktop Nav */}
        <nav className="hidden items-center gap-6 text-sm font-medium md:flex">
          <NavLink href="/" active={pathname === "/"}>خانه</NavLink>
          <NavLink href="/products" active={pathname.startsWith("/products")}>فروشگاه</NavLink>
          {settings.enableProxyOrders && (
            <NavLink href="/turkey" active={pathname.startsWith("/turkey")} highlight>
              خرید از ترکیه
            </NavLink>
          )}
          <NavLink href="/contact" active={pathname === "/contact"}>تماس با ما</NavLink>
          {isAdmin && (
            <NavLink href="/admin" active={pathname.startsWith("/admin")}>
              <ShieldCheck className="h-4 w-4" />
              مدیریت
            </NavLink>
          )}
        </nav>

        {/* Actions */}
        <div className="flex items-center gap-2">
          <form onSubmit={handleSearch} className="hidden items-center lg:flex">
            <div className="relative">
              <Search className="pointer-events-none absolute right-3 top-1/2 h-4 w-4 -translate-y-1/2 text-ink-faint" />
              <input
                value={search}
                onChange={(e) => setSearch(e.target.value)}
                placeholder="جست‌وجوی لباس، کفش، برند..."
                className="w-56 rounded-full border border-line bg-white py-2 pl-3 pr-9 text-xs outline-none transition focus:w-64 focus:border-brand"
              />
            </div>
          </form>

          <Link
            href={user ? "/account" : "/auth"}
            className="inline-flex items-center gap-1.5 rounded-xl border border-line bg-white px-3 py-2 text-xs font-semibold text-ink transition hover:border-ink/30"
          >
            <User className="h-4 w-4" />
            <span className="hidden sm:inline">{user ? user.firstName || "حساب من" : "ورود / ثبت‌نام"}</span>
          </Link>

          <Link
            href="/cart"
            className="relative inline-flex items-center gap-1.5 rounded-xl bg-brand-dark px-3 py-2 text-xs font-semibold text-white transition hover:opacity-90"
          >
            <ShoppingBag className="h-4 w-4" />
            <span className="hidden sm:inline">سبد</span>
            {(cart?.totalItems ?? 0) > 0 && (
              <span className="absolute -left-1.5 -top-1.5 flex h-5 min-w-5 items-center justify-center rounded-full bg-brand px-1 text-[10px] font-bold text-white tabular-nums">
                {cart?.totalItems}
              </span>
            )}
          </Link>
        </div>
      </div>

      {/* Mobile Drawer */}
      {menuOpen && (
        <div className="border-t border-line bg-white px-4 py-4 md:hidden">
          <form onSubmit={handleSearch} className="mb-4">
            <div className="relative">
              <Search className="pointer-events-none absolute right-3 top-1/2 h-4 w-4 -translate-y-1/2 text-ink-faint" />
              <input
                value={search}
                onChange={(e) => setSearch(e.target.value)}
                placeholder="جست‌وجوی لباس، کفش، برند..."
                className="input-field pr-9"
              />
            </div>
          </form>
          <div className="flex flex-col gap-2 text-sm font-medium">
            <Link href="/" onClick={() => setMenuOpen(false)} className="rounded-lg px-3 py-2 hover:bg-surface-subtle">خانه</Link>
            <Link href="/products" onClick={() => setMenuOpen(false)} className="rounded-lg px-3 py-2 hover:bg-surface-subtle">فروشگاه موجود</Link>
            {settings.enableProxyOrders && (
              <Link href="/turkey" onClick={() => setMenuOpen(false)} className="rounded-lg bg-brand-soft px-3 py-2 font-bold text-brand">
                خرید با لینک از ترکیه
              </Link>
            )}
            <Link href="/account/proxy-orders" onClick={() => setMenuOpen(false)} className="rounded-lg px-3 py-2 hover:bg-surface-subtle">سفارش‌های لینکی من</Link>
            <Link href="/contact" onClick={() => setMenuOpen(false)} className="rounded-lg px-3 py-2 hover:bg-surface-subtle">تماس با ما</Link>
            {isAdmin && (
              <Link href="/admin" onClick={() => setMenuOpen(false)} className="rounded-lg px-3 py-2 font-bold text-ink hover:bg-surface-subtle">
                پنل مدیریت
              </Link>
            )}
          </div>
        </div>
      )}
    </header>
  );
}

function NavLink({
  href,
  active,
  highlight,
  children
}: {
  href: string;
  active: boolean;
  highlight?: boolean;
  children: React.ReactNode;
}) {
  return (
    <Link
      href={href}
      className={`inline-flex items-center gap-1.5 transition ${
        highlight
          ? "rounded-full bg-brand-soft px-3.5 py-1.5 font-bold text-brand hover:opacity-85"
          : active
            ? "font-bold text-brand"
            : "text-ink-muted hover:text-ink"
      }`}
    >
      {children}
    </Link>
  );
}
