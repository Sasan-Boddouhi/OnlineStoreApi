import Link from "next/link";
import { ArrowLeft, CreditCard, Globe, PackageCheck, UploadCloud } from "lucide-react";
import {
  getServerCategoriesTree,
  getServerExchangeRates,
  getServerProducts,
  getServerStoreSettings
} from "@/lib/server-api";
import { HeroCampaignSlider } from "@/components/HeroCampaignSlider";
import { TurkeyLinkDock } from "@/components/TurkeyLinkDock";
import { FlashSaleSection } from "@/components/FlashSaleSection";
import { TabbedNewArrivals } from "@/components/TabbedNewArrivals";

const EDITORIAL_COLLECTIONS = [
  {
    key: "women",
    title: "پوشاک زنانه",
    subtitle: "پالتو، بافت، مانتو و استایل روزمره",
    image: "/images/prod-trench.jpg",
    fallbackQuery: "زنانه"
  },
  {
    key: "men",
    title: "پوشاک مردانه",
    subtitle: "کت، اورشرت، پیراهن و کلاسیک",
    image: "/images/prod-mens-jacket.jpg",
    fallbackQuery: "مردانه"
  },
  {
    key: "sneakers",
    title: "کفش و کتانی",
    subtitle: "کتانی چرم، اسپرت و روزمره",
    image: "/images/prod-sneaker.jpg",
    fallbackQuery: "کفش"
  },
  {
    key: "winter",
    title: "بوت و زمستانی",
    subtitle: "بوت چرم، کشمیر و کالکشن سرد",
    image: "/images/prod-boots.jpg",
    fallbackQuery: "بوت"
  }
];

const CURATED_BRANDS = [
  { name: "ZARA", origin: "Spain / TR" },
  { name: "MANGO", origin: "Spain / TR" },
  { name: "Trendyol", origin: "Turkey" },
  { name: "Bershka", origin: "Spain / TR" },
  { name: "Massimo Dutti", origin: "Luxury" },
  { name: "NIKE", origin: "Sportswear" },
  { name: "ADIDAS", origin: "Footwear" },
  { name: "LC Waikiki", origin: "Everyday" }
];

export default async function HomePage() {
  const [settings, rates, categories, newest, onSale] = await Promise.all([
    getServerStoreSettings(),
    getServerExchangeRates(),
    getServerCategoriesTree(),
    getServerProducts("sort=newest&pageNumber=1&pageSize=12"),
    getServerProducts("hasDiscount=true&sort=discount&pageNumber=1&pageSize=8")
  ]);

  const tryRate = rates.find((r) => r.currencyCode === "TRY" && r.effectiveRateRial > 0);
  const usdRate = rates.find((r) => r.currencyCode === "USD" && r.effectiveRateRial > 0);

  const matchCategoryHref = (title: string, fallbackQuery: string) => {
    const keyword = fallbackQuery;
    const match = categories.find(
      (c) => (c.name || "").includes(keyword) || (c.name ? title.includes(c.name) : false)
    );
    return match ? `/products?categoryId=${match.categoryId}` : `/products?q=${encodeURIComponent(fallbackQuery)}`;
  };

  return (
    <div className="bg-white pb-10">
      {/* 1. Full-Bleed Digistyle Editorial Campaign Hero */}
      <HeroCampaignSlider
        enableProxyOrders={settings.enableProxyOrders}
        tryRate={tryRate}
        usdRate={usdRate}
      />

      {/* 2. Floating Signature Turkey Buy-for-Me Instant Dock */}
      {settings.enableProxyOrders && <TurkeyLinkDock tryRate={tryRate} />}

      {/* 3. Tall Editorial Fashion Categories Grid (4-Column Portrait Cards) */}
      <section className="mx-auto mt-14 max-w-7xl px-4">
        <div className="mb-6 flex items-end justify-between">
          <div>
            <span className="text-[11px] font-extrabold tracking-widest text-brand">CURATED CATEGORIES</span>
            <h2 className="mt-1 text-2xl font-black text-ink sm:text-3xl">خرید بر اساس سبک و دسته‌بندی</h2>
          </div>
          <Link href="/products" className="inline-flex items-center gap-1 text-xs font-extrabold text-ink-muted hover:text-brand">
            همهٔ دسته‌ها
            <ArrowLeft className="h-3.5 w-3.5" />
          </Link>
        </div>

        <div className="grid grid-cols-2 gap-4 lg:grid-cols-4">
          {EDITORIAL_COLLECTIONS.map((col) => (
            <Link
              key={col.key}
              href={matchCategoryHref(col.title, col.fallbackQuery)}
              className="group relative aspect-[3/4] overflow-hidden rounded-2xl bg-surface-subtle"
            >
              <img
                src={col.image}
                alt={col.title}
                className="h-full w-full object-cover transition duration-700 group-hover:scale-105"
              />
              <div className="absolute inset-0 bg-gradient-to-t from-black/75 via-black/15 to-transparent" />
              <div className="absolute inset-x-4 bottom-4 text-white">
                <div className="text-lg font-black">{col.title}</div>
                <div className="mt-0.5 text-xs text-white/80">{col.subtitle}</div>
                <span className="mt-2.5 inline-flex items-center gap-1 text-[11px] font-bold text-amber-300 transition group-hover:gap-2">
                  مشاهده
                  <ArrowLeft className="h-3 w-3" />
                </span>
              </div>
            </Link>
          ))}
        </div>
      </section>

      {/* 4. Digistyle Signature Flash Sale Rail with Live Countdown */}
      <FlashSaleSection products={onSale.items} />

      {/* 5. New Arrivals with Live Category Filter Tabs */}
      <TabbedNewArrivals products={newest.items} categories={categories} />

      {/* 6. Exclusive Feature Spotlight: How Turkey Buy-for-Me Works */}
      {settings.enableProxyOrders && (
        <section className="mx-auto mt-20 max-w-7xl px-4">
          <div className="overflow-hidden rounded-3xl border border-line bg-surface-warm p-6 sm:p-10">
            <div className="mb-8 flex flex-wrap items-end justify-between gap-4">
              <div>
                <span className="inline-flex items-center gap-1.5 text-[11px] font-extrabold text-brand">
                  <Globe className="h-3.5 w-3.5" />
                  TURKEY PERSONAL SHOPPER
                </span>
                <h2 className="mt-1.5 text-2xl font-black text-ink sm:text-3xl">
                  خرید مستقیم با لینک از ترکیه، در ۴ قدم شفاف
                </h2>
                <p className="mt-1 text-sm text-ink-muted">
                  بدون نیاز به کارت ارزی یا واسطه‌های ناشناس — نرخ لحظه‌ای لیر و پیگیری دقیق تا تحویل
                </p>
              </div>
              <Link href="/turkey" className="btn-dark px-6 py-3 text-xs">
                ورود به محاسبه‌گر ترکیه
                <ArrowLeft className="h-4 w-4" />
              </Link>
            </div>

            <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
              {[
                {
                  icon: Globe,
                  num: "۰۱",
                  title: "لینک کالا را ارسال کنید",
                  desc: "آدرس محصول در ترندیول، زارا یا هر سایت خارجی را وارد کنید؛ قیمت خودکار بررسی یا دستی ثبت می‌شود."
                },
                {
                  icon: CreditCard,
                  num: "۰۲",
                  title: "قفل نرخ و دریافت شماره کارت",
                  desc: "پیش‌فاکتور شفاف به تومان با کارمزد و باربری محاسبه و شماره کارت جهت واریز نمایش داده می‌شود."
                },
                {
                  icon: UploadCloud,
                  num: "۰۳",
                  title: "آپلود فیش و تأیید ادمین",
                  desc: "تصویر فیش بانکی و کد پیگیری را در محیط امن ارسال می‌کنید تا تیم مالی واریز را تأیید کند."
                },
                {
                  icon: PackageCheck,
                  num: "۰۴",
                  title: "خرید در استانبول و ارسال به ایران",
                  desc: "خریدار ما در ترکیه سفارش را ثبت می‌کند و وضعیت ارسال بین‌المللی و پست داخلی در پنل شما ثبت می‌شود."
                }
              ].map((step) => (
                <div key={step.num} className="rounded-2xl border border-line bg-white p-5 transition hover:border-ink/25">
                  <div className="mb-4 flex items-center justify-between">
                    <span className="flex h-10 w-10 items-center justify-center rounded-xl bg-brand-soft text-brand">
                      <step.icon className="h-5 w-5" />
                    </span>
                    <span className="text-2xl font-black text-line tabular-nums">{step.num}</span>
                  </div>
                  <h3 className="text-sm font-extrabold text-ink">{step.title}</h3>
                  <p className="mt-2 text-xs leading-6 text-ink-muted">{step.desc}</p>
                </div>
              ))}
            </div>
          </div>
        </section>
      )}

      {/* 7. Popular Fashion Brands Strip */}
      <section className="mx-auto mt-16 max-w-7xl px-4">
        <div className="mb-5 flex items-center justify-between">
          <h2 className="text-lg font-black text-ink">محبوب‌ترین برندهای پوشاک و کفش</h2>
          <Link href="/turkey" className="text-xs font-bold text-brand hover:underline">
            سفارش مستقیم از سایت برندها ←
          </Link>
        </div>
        <div className="grid grid-cols-2 gap-3 sm:grid-cols-4 lg:grid-cols-8" dir="ltr">
          {CURATED_BRANDS.map((b) => (
            <Link
              key={b.name}
              href={`/products?q=${encodeURIComponent(b.name)}`}
              className="group flex flex-col items-center justify-center rounded-2xl border border-line bg-surface-warm px-3 py-5 text-center transition hover:border-ink hover:bg-white"
            >
              <span className="text-sm font-black tracking-tight text-ink group-hover:text-brand">
                {b.name}
              </span>
              <span className="mt-1 text-[10px] text-ink-faint">{b.origin}</span>
            </Link>
          ))}
        </div>
      </section>
    </div>
  );
}
