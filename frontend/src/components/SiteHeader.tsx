"use client";

import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { useEffect, useRef, useState } from "react";
import {
  ChevronDown,
  Flame,
  Globe,
  Heart,
  LogOut,
  Menu,
  Package,
  Search,
  ShieldCheck,
  ShoppingBag,
  Sparkles,
  User,
  X
} from "lucide-react";
import type { ExchangeRatePublic, PagedResult, ProductSummary } from "@/lib/api-types";
import { apiRequest } from "@/lib/client-api";
import { formatNumberFa, formatToman, extractRelativeMinutes } from "@/lib/money";
import { useApp } from "./AppProvider";

export function SiteHeader({ rates }: { rates: ExchangeRatePublic[] }) {
  const { settings, categories, user, isAdmin, cart, openCartDrawer, wishlistIds, logout } = useApp();
  const pathname = usePathname();
  const router = useRouter();

  const [search, setSearch] = useState("");
  const [searchFocused, setSearchFocused] = useState(false);
  const [searchResults, setSearchResults] = useState<ProductSummary[]>([]);
  const [searching, setSearching] = useState(false);
  const [menuOpen, setMenuOpen] = useState(false);
  const [accountOpen, setAccountOpen] = useState(false);
  const [megaOpenId, setMegaOpenId] = useState<number | null>(null);
  const searchBoxRef = useRef<HTMLDivElement>(null);

  const tryRate = rates.find((r) => r.currencyCode === "TRY" && r.effectiveRateRial > 0);
  const usdRate = rates.find((r) => r.currencyCode === "USD" && r.effectiveRateRial > 0);
  const eurRate = rates.find((r) => r.currencyCode === "EUR" && r.effectiveRateRial > 0);

  // Instant autocomplete search (Digistyle style)
  useEffect(() => {
    const q = search.trim();
    if (q.length < 2) {
      setSearchResults([]);
      return;
    }
    const timer = setTimeout(async () => {
      setSearching(true);
      try {
        const res = await apiRequest<PagedResult<ProductSummary>>(
          `/api/v1/products?q=${encodeURIComponent(q)}&pageSize=5`
        );
        setSearchResults(res.items || []);
      } catch {
        setSearchResults([]);
      } finally {
        setSearching(false);
      }
    }, 260);
    return () => clearTimeout(timer);
  }, [search]);

  // Close dropdowns on outside click
  useEffect(() => {
    const onClick = (e: MouseEvent) => {
      if (searchBoxRef.current && !searchBoxRef.current.contains(e.target as Node)) {
        setSearchFocused(false);
      }
    };
    document.addEventListener("mousedown", onClick);
    return () => document.removeEventListener("mousedown", onClick);
  }, []);

  const handleSearch = (e: React.FormEvent) => {
    e.preventDefault();
    const q = search.trim();
    setSearchFocused(false);
    setMenuOpen(false);
    router.push(q ? `/products?q=${encodeURIComponent(q)}` : "/products");
  };

  const activeMegaCat = categories.find((c) => c.categoryId === megaOpenId);

  return (
    <header
      className="sticky top-0 z-40 border-b border-line bg-white/95 backdrop-blur-md"
      onMouseLeave={() => setMegaOpenId(null)}
    >
      {/* Tier 1: Sleek Dark Live FX & Turkey Ribbon */}
      {(settings.enableProxyOrders || tryRate || usdRate) && (
        <div className="bg-brand-dark text-[11px] text-stone-300">
          <div className="mx-auto flex max-w-7xl flex-wrap items-center justify-between gap-x-4 gap-y-1 px-4 py-2">
            <div className="flex flex-wrap items-center gap-x-4 gap-y-1">
              <span className="inline-flex items-center gap-1.5 font-bold text-white">
                <span className="h-2 w-2 animate-pulse rounded-full bg-emerald-400" />
                نرخ لحظه‌ای خرید از ترکیه:
              </span>
              {tryRate ? (
                <span className="tabular-nums">
                  لیر ترکیه <strong className="font-extrabold text-white">{formatToman(tryRate.effectiveRateRial)}</strong>
                </span>
              ) : (
                <span className="text-stone-400">نرخ لیر تنظیم نشده</span>
              )}
              {usdRate && (
                <span className="hidden tabular-nums border-r border-white/15 pr-4 sm:inline">
                  دلار <strong className="font-extrabold text-white">{formatToman(usdRate.effectiveRateRial)}</strong>
                </span>
              )}
              {eurRate && (
                <span className="hidden tabular-nums border-r border-white/15 pr-4 lg:inline">
                  یورو <strong className="font-extrabold text-white">{formatToman(eurRate.effectiveRateRial)}</strong>
                </span>
              )}
              {tryRate && (
                <span className="hidden text-stone-400 xl:inline">
                  ({extractRelativeMinutes(tryRate.updatedAtUtc)})
                </span>
              )}
            </div>
            {settings.enableProxyOrders && (
              <Link
                href="/turkey"
                className="inline-flex items-center gap-1 font-bold text-amber-300 transition hover:text-white"
              >
                <Sparkles className="h-3 w-3" />
                محاسبه و سفارش لینک ترندیول / زارا ←
              </Link>
            )}
          </div>
        </div>
      )}

      {/* Tier 2: Main Brand, Live Search, User & Bag */}
      <div className="mx-auto flex max-w-7xl items-center justify-between gap-4 px-4 py-3.5">
        {/* Right: Mobile menu + Editorial Wordmark */}
        <div className="flex items-center gap-3">
          <button
            type="button"
            className="rounded-xl p-2 text-ink hover:bg-surface-subtle md:hidden"
            onClick={() => setMenuOpen((v) => !v)}
            aria-label="منو"
          >
            {menuOpen ? <X className="h-5 w-5" /> : <Menu className="h-5 w-5" />}
          </button>

          <Link href="/" className="flex items-center gap-3">
            {settings.logoUrl ? (
              <img src={settings.logoUrl} alt={settings.storeName} className="h-9 w-auto object-contain" />
            ) : (
              <span className="flex h-10 w-10 items-center justify-center rounded-xl bg-ink text-sm font-black tracking-tight text-white">
                {settings.storeName.slice(0, 1)}
              </span>
            )}
            <div className="leading-tight">
              <div className="text-base font-black tracking-tight text-ink sm:text-lg">
                {settings.storeName}
              </div>
              <div className="hidden text-[11px] font-medium text-ink-muted sm:block">
                استایل مدرن · موجودی ایران + خرید مستقیم از ترکیه
              </div>
            </div>
          </Link>
        </div>

        {/* Center: Digistyle-style Instant Search */}
        <div ref={searchBoxRef} className="relative hidden max-w-xl flex-1 md:block">
          <form onSubmit={handleSearch}>
            <Search className="pointer-events-none absolute right-4 top-1/2 h-4 w-4 -translate-y-1/2 text-ink-faint" />
            <input
              value={search}
              onFocus={() => setSearchFocused(true)}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="جست‌وجو در میان لباس، کفش، کتانی، برند..."
              className="w-full rounded-full border border-line bg-surface-warm py-2.5 pl-4 pr-11 text-xs text-ink outline-none transition placeholder:text-ink-faint focus:border-ink focus:bg-white"
            />
          </form>

          {searchFocused && (
            <div className="animate-fade-in absolute left-0 right-0 top-[calc(100%+8px)] z-50 overflow-hidden rounded-2xl border border-line bg-white shadow-editorial-lg">
              {search.trim().length < 2 ? (
                <div className="p-4">
                  <div className="mb-2.5 text-[11px] font-bold text-ink-muted">جست‌وجوهای محبوب</div>
                  <div className="flex flex-wrap gap-1.5">
                    {["پالتو", "کتانی", "بافت", "کیف چرم", "بوت چرم", "بلیزر", "شلوار جین"].map((term) => (
                      <button
                        key={term}
                        type="button"
                        onClick={() => {
                          setSearch(term);
                          setSearchFocused(false);
                          router.push(`/products?q=${encodeURIComponent(term)}`);
                        }}
                        className="rounded-full border border-line bg-surface-warm px-3 py-1 text-xs font-medium text-ink transition hover:border-ink"
                      >
                        {term}
                      </button>
                    ))}
                  </div>
                  {settings.enableProxyOrders && (
                    <Link
                      href="/turkey"
                      onClick={() => setSearchFocused(false)}
                      className="mt-4 flex items-center justify-between rounded-xl bg-brand-soft px-3.5 py-2.5 text-xs font-bold text-brand transition hover:opacity-90"
                    >
                      <span className="flex items-center gap-2">
                        <Globe className="h-4 w-4" />
                        کالای موردنظرتان در سایت‌های ترکیه است؟ لینک آن را محاسبه کنید
                      </span>
                      <span>←</span>
                    </Link>
                  )}
                </div>
              ) : searching ? (
                <div className="p-5 text-center text-xs text-ink-muted">در حال جست‌وجو...</div>
              ) : searchResults.length > 0 ? (
                <div className="divide-y divide-line">
                  {searchResults.map((p) => (
                    <Link
                      key={p.productId}
                      href={`/products/${p.slug}`}
                      onClick={() => setSearchFocused(false)}
                      className="flex items-center gap-3 px-4 py-2.5 transition hover:bg-surface-warm"
                    >
                      <div className="h-12 w-9 shrink-0 overflow-hidden rounded-lg bg-surface-subtle">
                        {p.primaryImageUrl && (
                          <img src={p.primaryImageUrl} alt={p.name} className="h-full w-full object-cover" />
                        )}
                      </div>
                      <div className="min-w-0 flex-1">
                        <div className="truncate text-xs font-bold text-ink">{p.name}</div>
                        <div className="text-[11px] text-ink-muted">{p.brandName || p.categoryName}</div>
                      </div>
                      <span className="text-xs font-extrabold text-ink tabular-nums">
                        {p.minPrice ? formatToman(p.minPrice) : ""}
                      </span>
                    </Link>
                  ))}
                  <button
                    type="button"
                    onClick={handleSearch}
                    className="w-full bg-surface-warm py-2.5 text-center text-xs font-bold text-brand hover:underline"
                  >
                    مشاهدهٔ همهٔ نتایج «{search}» ←
                  </button>
                </div>
              ) : (
                <div className="p-5 text-center text-xs text-ink-muted">
                  نتیجه‌ای در موجودی فروشگاه پیدا نشد — می‌توانید از بخش{" "}
                  <Link href="/turkey" onClick={() => setSearchFocused(false)} className="font-bold text-brand underline">
                    خرید از ترکیه
                  </Link>{" "}
                  سفارش دهید.
                </div>
              )}
            </div>
          )}
        </div>

        {/* Left: Account, Wishlist, Bag Drawer */}
        <div className="flex items-center gap-2">
          {/* Account */}
          <div className="relative">
            {user ? (
              <>
                <button
                  type="button"
                  onClick={() => setAccountOpen((v) => !v)}
                  className="inline-flex items-center gap-1.5 rounded-xl border border-line bg-white px-3 py-2 text-xs font-semibold text-ink transition hover:border-ink/40"
                >
                  <User className="h-4 w-4" />
                  <span className="hidden max-w-28 truncate sm:inline">{user.fullName || user.firstName || "حساب من"}</span>
                  <ChevronDown className="hidden h-3.5 w-3.5 text-ink-muted sm:inline" />
                </button>
                {accountOpen && (
                  <div
                    onMouseLeave={() => setAccountOpen(false)}
                    className="animate-fade-in absolute left-0 top-[calc(100%+8px)] z-50 w-52 overflow-hidden rounded-2xl border border-line bg-white p-1.5 shadow-editorial-lg"
                  >
                    <Link href="/account" onClick={() => setAccountOpen(false)} className="flex items-center gap-2 rounded-xl px-3 py-2 text-xs font-semibold text-ink hover:bg-surface-warm">
                      <User className="h-4 w-4 text-ink-muted" />
                      پروفایل و سفارش‌ها
                    </Link>
                    <Link href="/account/proxy-orders" onClick={() => setAccountOpen(false)} className="flex items-center gap-2 rounded-xl px-3 py-2 text-xs font-semibold text-ink hover:bg-surface-warm">
                      <Globe className="h-4 w-4 text-brand" />
                      سفارش‌های ترکیه من
                    </Link>
                    {isAdmin && (
                      <Link href="/admin" onClick={() => setAccountOpen(false)} className="flex items-center gap-2 rounded-xl px-3 py-2 text-xs font-bold text-brand hover:bg-brand-soft">
                        <ShieldCheck className="h-4 w-4" />
                        پنل مدیریت
                      </Link>
                    )}
                    <div className="my-1 border-t border-line" />
                    <button
                      type="button"
                      onClick={() => {
                        setAccountOpen(false);
                        void logout();
                      }}
                      className="flex w-full items-center gap-2 rounded-xl px-3 py-2 text-xs font-semibold text-red-600 hover:bg-red-50"
                    >
                      <LogOut className="h-4 w-4" />
                      خروج از حساب
                    </button>
                  </div>
                )}
              </>
            ) : (
              <Link
                href="/auth"
                className="inline-flex items-center gap-1.5 rounded-xl border border-line bg-white px-3.5 py-2 text-xs font-semibold text-ink transition hover:border-ink/40"
              >
                <User className="h-4 w-4" />
                <span className="hidden sm:inline">ورود / ثبت‌نام</span>
              </Link>
            )}
          </div>

          {/* Wishlist */}
          <Link
            href="/account"
            className="relative hidden h-9 w-9 items-center justify-center rounded-xl border border-line bg-white text-ink transition hover:border-ink/40 sm:inline-flex"
            aria-label="علاقه‌مندی‌ها"
            title="علاقه‌مندی‌ها"
          >
            <Heart className="h-4 w-4" />
            {wishlistIds.size > 0 && (
              <span className="absolute -left-1 -top-1 flex h-4 min-w-4 items-center justify-center rounded-full bg-brand px-1 text-[9px] font-bold text-white tabular-nums">
                {formatNumberFa(wishlistIds.size)}
              </span>
            )}
          </Link>

          {/* Bag Drawer Trigger */}
          <button
            type="button"
            onClick={openCartDrawer}
            className="relative inline-flex items-center gap-2 rounded-xl bg-ink px-3.5 py-2 text-xs font-bold text-white transition hover:opacity-90"
          >
            <ShoppingBag className="h-4 w-4" />
            <span className="hidden sm:inline">سبد خرید</span>
            {(cart?.totalItems ?? 0) > 0 && (
              <span className="flex h-5 min-w-5 items-center justify-center rounded-full bg-brand px-1 text-[10px] font-black text-white tabular-nums">
                {formatNumberFa(cart?.totalItems)}
              </span>
            )}
          </button>
        </div>
      </div>

      {/* Tier 3: Digistyle Editorial Navigation & Mega-Menu Bar */}
      <div className="hidden border-t border-line/70 bg-white md:block">
        <div className="mx-auto flex max-w-7xl items-center justify-between px-4">
          <nav className="flex items-center gap-1 text-[13px] font-semibold">
            <Link
              href="/products"
              onMouseEnter={() => setMegaOpenId(null)}
              className={`border-b-2 px-3 py-3 transition ${
                pathname === "/products" ? "border-ink text-ink" : "border-transparent text-ink-muted hover:text-ink"
              }`}
            >
              همهٔ محصولات
            </Link>

            {categories.slice(0, 5).map((cat) => (
              <Link
                key={cat.categoryId}
                href={`/products?categoryId=${cat.categoryId}`}
                onMouseEnter={() => setMegaOpenId(cat.categoryId)}
                className={`inline-flex items-center gap-1 border-b-2 px-3 py-3 transition ${
                  megaOpenId === cat.categoryId
                    ? "border-ink text-ink"
                    : "border-transparent text-ink-muted hover:text-ink"
                }`}
              >
                {cat.name}
                {cat.children && cat.children.length > 0 && <ChevronDown className="h-3 w-3 opacity-60" />}
              </Link>
            ))}

            <Link
              href="/products?hasDiscount=true&sort=discount"
              onMouseEnter={() => setMegaOpenId(null)}
              className="inline-flex items-center gap-1 border-b-2 border-transparent px-3 py-3 font-bold text-brand transition hover:border-brand"
            >
              <Flame className="h-3.5 w-3.5" />
              شگفت‌انگیزها
            </Link>
          </nav>

          <div className="flex items-center gap-3 py-1.5">
            {settings.enableProxyOrders && (
              <Link
                href="/turkey"
                onMouseEnter={() => setMegaOpenId(null)}
                className={`inline-flex items-center gap-1.5 rounded-full px-4 py-1.5 text-xs font-extrabold transition ${
                  pathname.startsWith("/turkey")
                    ? "bg-brand text-white"
                    : "bg-brand-soft text-brand hover:bg-brand hover:text-white"
                }`}
              >
                <Globe className="h-3.5 w-3.5" />
                خرید با لینک از ترکیه
              </Link>
            )}
            {isAdmin && (
              <Link
                href="/admin"
                className="inline-flex items-center gap-1 rounded-full border border-line px-3 py-1.5 text-xs font-bold text-ink hover:border-ink"
              >
                <ShieldCheck className="h-3.5 w-3.5 text-brand" />
                مدیریت
              </Link>
            )}
          </div>
        </div>

        {/* Mega-Menu Dropdown Panel */}
        {activeMegaCat && (
          <div className="animate-fade-in absolute left-0 right-0 top-full z-40 border-b border-line bg-white shadow-editorial-lg">
            <div className="mx-auto grid max-w-7xl gap-8 px-6 py-7 md:grid-cols-12">
              <div className="md:col-span-7">
                <div className="mb-3 flex items-center justify-between border-b border-line pb-2">
                  <Link
                    href={`/products?categoryId=${activeMegaCat.categoryId}`}
                    onClick={() => setMegaOpenId(null)}
                    className="text-sm font-black text-ink hover:text-brand"
                  >
                    مشاهدهٔ همه در {activeMegaCat.name} ←
                  </Link>
                </div>
                {activeMegaCat.children && activeMegaCat.children.length > 0 ? (
                  <div className="grid grid-cols-2 gap-x-6 gap-y-2.5 sm:grid-cols-3">
                    {activeMegaCat.children.map((sub) => (
                      <Link
                        key={sub.categoryId}
                        href={`/products?categoryId=${sub.categoryId}`}
                        onClick={() => setMegaOpenId(null)}
                        className="rounded-lg px-2 py-1.5 text-xs font-medium text-ink-muted transition hover:bg-surface-warm hover:text-ink"
                      >
                        {sub.name}
                      </Link>
                    ))}
                  </div>
                ) : (
                  <div className="flex flex-wrap gap-2 pt-2">
                    <Link
                      href={`/products?categoryId=${activeMegaCat.categoryId}&sort=newest`}
                      onClick={() => setMegaOpenId(null)}
                      className="rounded-full border border-line px-3.5 py-1.5 text-xs font-semibold hover:border-ink"
                    >
                      جدیدترین‌های {activeMegaCat.name}
                    </Link>
                    <Link
                      href={`/products?categoryId=${activeMegaCat.categoryId}&hasDiscount=true`}
                      onClick={() => setMegaOpenId(null)}
                      className="rounded-full border border-brand/30 bg-brand-soft px-3.5 py-1.5 text-xs font-semibold text-brand"
                    >
                      تخفیف‌دارهای {activeMegaCat.name}
                    </Link>
                  </div>
                )}
              </div>

              <div className="md:col-span-5">
                <div className="flex items-center justify-between gap-4 rounded-2xl bg-surface-warm p-5">
                  <div>
                    <div className="text-[11px] font-bold text-brand">سرویس اختصاصی</div>
                    <div className="mt-1 text-sm font-black text-ink">
                      مدل دلخواهتان را در ترندیول یا زارا دیده‌اید؟
                    </div>
                    <p className="mt-1.5 text-xs leading-5 text-ink-muted">
                      لینک آن را وارد کنید تا دقیقاً با نرخ لحظه‌ای لیر برایتان بخریم.
                    </p>
                    <Link
                      href="/turkey"
                      onClick={() => setMegaOpenId(null)}
                      className="mt-3 inline-flex items-center gap-1 text-xs font-extrabold text-brand hover:underline"
                    >
                      محاسبهٔ قیمت به تومان ←
                    </Link>
                  </div>
                  <Package className="h-12 w-12 shrink-0 text-ink/15" />
                </div>
              </div>
            </div>
          </div>
        )}
      </div>

      {/* Mobile Navigation Drawer */}
      {menuOpen && (
        <div className="border-t border-line bg-white px-4 py-4 md:hidden">
          <form onSubmit={handleSearch} className="mb-4">
            <div className="relative">
              <Search className="pointer-events-none absolute right-3.5 top-1/2 h-4 w-4 -translate-y-1/2 text-ink-faint" />
              <input
                value={search}
                onChange={(e) => setSearch(e.target.value)}
                placeholder="جست‌وجوی لباس، کفش، برند..."
                className="input-field pr-10"
              />
            </div>
          </form>
          <div className="flex flex-col gap-1 text-sm font-semibold">
            <Link href="/" onClick={() => setMenuOpen(false)} className="rounded-xl px-3 py-2.5 hover:bg-surface-warm">خانه</Link>
            <Link href="/products" onClick={() => setMenuOpen(false)} className="rounded-xl px-3 py-2.5 hover:bg-surface-warm">همهٔ محصولات</Link>
            {categories.slice(0, 5).map((cat) => (
              <Link
                key={cat.categoryId}
                href={`/products?categoryId=${cat.categoryId}`}
                onClick={() => setMenuOpen(false)}
                className="rounded-xl px-3 py-2 text-xs text-ink-muted hover:bg-surface-warm hover:text-ink"
              >
                {cat.name}
              </Link>
            ))}
            <Link href="/products?hasDiscount=true&sort=discount" onClick={() => setMenuOpen(false)} className="rounded-xl px-3 py-2.5 font-bold text-brand hover:bg-brand-soft">
              پیشنهادهای شگفت‌انگیز
            </Link>
            {settings.enableProxyOrders && (
              <Link href="/turkey" onClick={() => setMenuOpen(false)} className="mt-1 rounded-xl bg-brand px-3 py-2.5 text-center font-bold text-white">
                خرید با لینک از ترکیه
              </Link>
            )}
            <Link href="/account/proxy-orders" onClick={() => setMenuOpen(false)} className="rounded-xl px-3 py-2.5 hover:bg-surface-warm">پیگیری سفارش‌های ترکیه</Link>
            <Link href="/contact" onClick={() => setMenuOpen(false)} className="rounded-xl px-3 py-2.5 hover:bg-surface-warm">تماس با ما</Link>
            {isAdmin && (
              <Link href="/admin" onClick={() => setMenuOpen(false)} className="rounded-xl px-3 py-2.5 font-bold text-brand hover:bg-brand-soft">
                پنل مدیریت
              </Link>
            )}
          </div>
        </div>
      )}
    </header>
  );
}
