import Link from "next/link";
import { ArrowLeft, CreditCard, Globe, PackageCheck, ShoppingBag, Sparkles, UploadCloud } from "lucide-react";
import {
  getServerCategoriesTree,
  getServerExchangeRates,
  getServerProducts,
  getServerStoreSettings
} from "@/lib/server-api";
import { formatToman, extractRelativeMinutes } from "@/lib/money";
import { ProductCard } from "@/components/ProductCard";
import { TurkeyLinkHeroBar } from "@/components/TurkeyLinkHeroBar";

const TURKEY_BRANDS = [
  { name: "Trendyol", tag: "پوشاک و کفش", color: "from-orange-50 to-amber-50 text-orange-900 border-orange-200/70" },
  { name: "ZARA TR", tag: "مد روز و بوتیک", color: "from-stone-100 to-white text-stone-900 border-stone-200" },
  { name: "MANGO", tag: "زنانه و رسمی", color: "from-zinc-100 to-stone-50 text-zinc-900 border-zinc-200" },
  { name: "Bershka", tag: "استریت‌ویر", color: "from-neutral-100 to-white text-neutral-900 border-neutral-200" },
  { name: "LC Waikiki", tag: "روزمره و اقتصادی", color: "from-blue-50 to-sky-50 text-blue-900 border-blue-200/70" },
  { name: "Adidas / Nike TR", tag: "کفش و ورزشی", color: "from-emerald-50 to-teal-50 text-emerald-900 border-emerald-200/70" }
];

export default async function HomePage() {
  const [settings, rates, categories, newest, onSale] = await Promise.all([
    getServerStoreSettings(),
    getServerExchangeRates(),
    getServerCategoriesTree(),
    getServerProducts("sort=newest&pageNumber=1&pageSize=8"),
    getServerProducts("hasDiscount=true&sort=discount&pageNumber=1&pageSize=4")
  ]);

  const tryRate = rates.find((r) => r.currencyCode === "TRY" && r.effectiveRateRial > 0);
  const usdRate = rates.find((r) => r.currencyCode === "USD" && r.effectiveRateRial > 0);

  return (
    <div className="mx-auto max-w-7xl px-4 py-8 sm:py-12">
      {/* Editorial Hero */}
      <section className="card overflow-hidden bg-gradient-to-l from-white via-surface to-brand-soft/60 p-6 sm:p-10 lg:p-14">
        <div className="grid items-center gap-10 lg:grid-cols-12">
          <div className="lg:col-span-7">
            <div className="inline-flex items-center gap-2 rounded-full border border-brand/20 bg-white px-3.5 py-1 text-xs font-semibold text-brand">
              <Sparkles className="h-3.5 w-3.5" />
              پوشاک و کفش موجود در ایران + خرید مستقیم از ترکیه
            </div>
            <h1 className="mt-5 text-3xl font-black leading-[1.35] tracking-tight text-ink sm:text-4xl lg:text-[42px]">
              هر لباس یا کفشی که در <span className="text-brand">ترکیه</span> پسندیدید، همین‌جا به تومان سفارش دهید
            </h1>
            <p className="mt-4 max-w-2xl text-sm leading-8 text-ink-muted sm:text-base">
              لینک محصول از ترندیول، زارا، منگو یا هر سایت خارجی دیگر را وارد کنید تا قیمت دقیق به تومان با نرخ لحظه‌ای
              لیر و دلار محاسبه شود؛ یا از مجموعهٔ آمادهٔ ارسال فروشگاه خرید کنید.
            </p>

            {settings.enableProxyOrders && <TurkeyLinkHeroBar />}

            <div className="mt-6 flex flex-wrap items-center gap-3 text-xs text-ink-muted">
              <Link href="/products" className="btn-secondary py-2.5 text-xs">
                مشاهدهٔ پوشاک و کفش موجود
              </Link>
              {tryRate && (
                <span className="inline-flex items-center gap-1.5 rounded-full bg-white px-3 py-1.5 border border-line tabular-nums">
                  <Globe className="h-3.5 w-3.5 text-brand" />
                  لیر امروز: <strong className="text-ink">{formatToman(tryRate.effectiveRateRial)}</strong>
                  <span className="text-ink-faint">({extractRelativeMinutes(tryRate.updatedAtUtc)})</span>
                </span>
              )}
              {usdRate && (
                <span className="inline-flex items-center gap-1.5 rounded-full bg-white px-3 py-1.5 border border-line tabular-nums">
                  دلار امروز: <strong className="text-ink">{formatToman(usdRate.effectiveRateRial)}</strong>
                </span>
              )}
            </div>
          </div>

          {/* Side Visual Showcase */}
          <div className="grid grid-cols-2 gap-3 lg:col-span-5">
            {TURKEY_BRANDS.slice(0, 4).map((b) => (
              <Link
                key={b.name}
                href="/turkey"
                className={`rounded-2xl border bg-gradient-to-br p-5 transition hover:-translate-y-0.5 hover:shadow-editorial ${b.color}`}
              >
                <div className="text-[11px] font-medium opacity-70">{b.tag}</div>
                <div className="mt-2 text-lg font-black tracking-tight" dir="ltr">
                  {b.name}
                </div>
                <div className="mt-4 inline-flex items-center gap-1 text-[11px] font-semibold">
                  سفارش با لینک
                  <ArrowLeft className="h-3 w-3" />
                </div>
              </Link>
            ))}
          </div>
        </div>
      </section>

      {/* How Turkey Buy-for-Me Works */}
      {settings.enableProxyOrders && (
        <section className="mt-14">
          <div className="mb-6 flex items-end justify-between gap-4">
            <div>
              <h2 className="text-xl font-extrabold text-ink sm:text-2xl">
                خرید از ترکیه در ۴ قدم ساده
              </h2>
              <p className="mt-1 text-sm text-ink-muted">شفاف، سریع و قابل رهگیری تا تحویل درب منزل</p>
            </div>
            <Link href="/turkey" className="text-sm font-bold text-brand hover:underline">
              شروع محاسبه ←
            </Link>
          </div>
          <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
            {[
              { icon: Globe, num: "۱", title: "لینک کالا را بفرستید", desc: "آدرس محصول را کپی کنید؛ قیمت و ارز خودکار بررسی یا دستی وارد می‌شود." },
              { icon: CreditCard, num: "۲", title: "محاسبهٔ تومان و کارت‌به‌کارت", desc: "نرخ لیر/دلار قفل می‌شود و شماره کارت جهت واریز آنی نمایش داده می‌شود." },
              { icon: UploadCloud, num: "۳", title: "ارسال فیش و تأیید ادمین", desc: "تصویر فیش و کد پیگیری را آپلود کنید تا تیم ما واریز را تأیید کند." },
              { icon: PackageCheck, num: "۴", title: "خرید در ترکیه و ارسال", desc: "کالا توسط همکار ما در ترکیه خریداری و با کد رهگیری به دستتان می‌رسد." }
            ].map((step) => (
              <div key={step.num} className="card p-5">
                <div className="mb-4 flex items-center justify-between">
                  <span className="flex h-10 w-10 items-center justify-center rounded-xl bg-brand-soft text-brand">
                    <step.icon className="h-5 w-5" />
                  </span>
                  <span className="text-2xl font-black text-line">{step.num}</span>
                </div>
                <h3 className="text-sm font-bold text-ink">{step.title}</h3>
                <p className="mt-1.5 text-xs leading-6 text-ink-muted">{step.desc}</p>
              </div>
            ))}
          </div>
        </section>
      )}

      {/* Categories */}
      {categories.length > 0 && (
        <section className="mt-16">
          <div className="mb-6 flex items-end justify-between">
            <h2 className="text-xl font-extrabold text-ink sm:text-2xl">دسته‌بندی‌های فروشگاه</h2>
            <Link href="/products" className="text-sm font-semibold text-ink-muted hover:text-brand">
              همهٔ کالاها ←
            </Link>
          </div>
          <div className="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-6">
            {categories.slice(0, 6).map((cat) => (
              <Link
                key={cat.categoryId}
                href={`/products?categoryId=${cat.categoryId}`}
                className="card flex flex-col items-center gap-3 p-5 text-center transition hover:border-brand/40"
              >
                <div className="flex h-12 w-12 items-center justify-center rounded-2xl bg-surface-subtle text-brand">
                  <ShoppingBag className="h-5 w-5" />
                </div>
                <span className="text-sm font-semibold text-ink">{cat.categoryName}</span>
              </Link>
            ))}
          </div>
        </section>
      )}

      {/* On Sale */}
      {onSale.items.length > 0 && (
        <section className="mt-16">
          <div className="mb-6 flex items-end justify-between">
            <div>
              <h2 className="text-xl font-extrabold text-ink sm:text-2xl">پیشنهادهای شگفت‌انگیز</h2>
              <p className="mt-1 text-sm text-ink-muted">پوشاک و کفش آمادهٔ ارسال با تخفیف ویژه</p>
            </div>
            <Link href="/products?hasDiscount=true&sort=discount" className="text-sm font-bold text-brand hover:underline">
              مشاهدهٔ همه ←
            </Link>
          </div>
          <div className="grid grid-cols-2 gap-4 md:grid-cols-4">
            {onSale.items.map((p) => (
              <ProductCard key={p.productId} product={p} />
            ))}
          </div>
        </section>
      )}

      {/* Newest Products */}
      <section className="mt-16">
        <div className="mb-6 flex items-end justify-between">
          <div>
            <h2 className="text-xl font-extrabold text-ink sm:text-2xl">تازه‌ترین‌های موجود در انبار</h2>
            <p className="mt-1 text-sm text-ink-muted">ارسال فوری به سراسر کشور</p>
          </div>
          <Link href="/products" className="text-sm font-bold text-ink-muted hover:text-brand">
            فروشگاه کامل ←
          </Link>
        </div>
        {newest.items.length > 0 ? (
          <div className="grid grid-cols-2 gap-4 md:grid-cols-4">
            {newest.items.map((p) => (
              <ProductCard key={p.productId} product={p} />
            ))}
          </div>
        ) : (
          <div className="card p-10 text-center">
            <ShoppingBag className="mx-auto h-10 w-10 text-ink-faint" />
            <h3 className="mt-3 text-base font-bold text-ink">هنوز محصولی در فروشگاه ثبت نشده است</h3>
            <p className="mt-1.5 text-sm text-ink-muted">
              می‌توانید از پنل مدیریت پریست «پوشاک و کفش» را با یک کلیک فعال کنید یا سفارش لینکی از ترکیه ثبت نمایید.
            </p>
            <div className="mt-5 flex justify-center gap-3">
              <Link href="/turkey" className="btn-primary">خرید با لینک از ترکیه</Link>
              <Link href="/admin" className="btn-secondary">ورود به پنل مدیریت</Link>
            </div>
          </div>
        )}
      </section>
    </div>
  );
}
