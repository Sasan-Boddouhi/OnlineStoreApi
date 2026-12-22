"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import {
  Coins,
  Globe,
  LayoutDashboard,
  Lock,
  Package,
  Settings,
  ShoppingBag,
  ArrowRight
} from "lucide-react";
import { useApp } from "@/components/AppProvider";

const NAV_ITEMS = [
  { href: "/admin", label: "داشبورد", icon: LayoutDashboard, exact: true },
  { href: "/admin/proxy-orders", label: "سفارش‌های ترکیه", icon: Globe },
  { href: "/admin/exchange-rates", label: "نرخ ارز و قوانین", icon: Coins },
  { href: "/admin/orders", label: "سفارش‌های فروشگاه", icon: ShoppingBag },
  { href: "/admin/catalog", label: "کاتالوگ و پریست", icon: Package },
  { href: "/admin/settings", label: "تنظیمات و کارت‌به‌کارت", icon: Settings }
];

export default function AdminLayout({ children }: { children: React.ReactNode }) {
  const { user, isAdmin, authLoading } = useApp();
  const pathname = usePathname();

  if (authLoading) {
    return (
      <div className="mx-auto max-w-7xl px-4 py-16">
        <div className="card p-10 text-center text-sm text-ink-muted">در حال بررسی دسترسی مدیریت...</div>
      </div>
    );
  }

  if (!user || !isAdmin) {
    return (
      <div className="mx-auto max-w-lg px-4 py-20">
        <div className="card p-8 text-center">
          <div className="mx-auto mb-4 flex h-14 w-14 items-center justify-center rounded-2xl bg-brand-soft text-brand">
            <Lock className="h-6 w-6" />
          </div>
          <h1 className="mb-2 text-xl font-extrabold text-ink">دسترسی محدود به مدیر فروشگاه</h1>
          <p className="mb-6 text-sm leading-7 text-ink-muted">
            {user
              ? "حساب فعلی شما نقش مدیریت ندارد. برای ورود به پنل ادمین با حساب مدیر وارد شوید."
              : "برای مدیریت سفارش‌های خرید از ترکیه، نرخ ارز و تنظیمات کارت‌به‌کارت ابتدا وارد شوید."}
          </p>
          <div className="flex flex-wrap justify-center gap-3">
            <Link href="/auth?next=/admin" className="btn-primary">
              ورود با حساب مدیر
            </Link>
            <Link href="/" className="btn-secondary">
              <ArrowRight className="h-4 w-4" />
              بازگشت به فروشگاه
            </Link>
          </div>
        </div>
      </div>
    );
  }

  return (
    <div className="mx-auto max-w-7xl px-4 py-8">
      <div className="grid gap-6 lg:grid-cols-[240px_1fr]">
        <aside className="lg:sticky lg:top-28 lg:self-start">
          <div className="card p-3">
            <div className="mb-3 border-b border-line px-3 pb-3 pt-1">
              <div className="text-xs font-semibold text-ink-faint">پنل مدیریت</div>
              <div className="mt-0.5 truncate text-sm font-extrabold text-ink">
                {user.fullName || `${user.firstName || ""} ${user.lastName || ""}`.trim() || user.phoneNumber}
              </div>
            </div>
            <nav className="flex flex-row gap-1 overflow-x-auto lg:flex-col">
              {NAV_ITEMS.map((item) => {
                const Icon = item.icon;
                const active = item.exact
                  ? pathname === item.href
                  : pathname.startsWith(item.href);
                return (
                  <Link
                    key={item.href}
                    href={item.href}
                    className={`flex shrink-0 items-center gap-2.5 rounded-xl px-3 py-2.5 text-sm font-semibold transition ${
                      active
                        ? "bg-brand text-white"
                        : "text-ink-muted hover:bg-surface-subtle hover:text-ink"
                    }`}
                  >
                    <Icon className="h-4 w-4 shrink-0" />
                    <span>{item.label}</span>
                  </Link>
                );
              })}
            </nav>
            <div className="mt-3 border-t border-line pt-3">
              <Link
                href="/"
                className="flex items-center gap-2 rounded-xl px-3 py-2 text-xs font-semibold text-ink-muted hover:bg-surface-subtle hover:text-ink"
              >
                <ArrowRight className="h-3.5 w-3.5" />
                مشاهدهٔ فروشگاه
              </Link>
            </div>
          </div>
        </aside>

        <section className="min-w-0">{children}</section>
      </div>
    </div>
  );
}
