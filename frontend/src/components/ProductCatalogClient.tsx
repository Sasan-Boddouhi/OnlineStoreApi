"use client";

import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { useState } from "react";
import {
  ArrowUpDown,
  ChevronLeft,
  ChevronRight,
  Globe,
  Search,
  SlidersHorizontal,
  X
} from "lucide-react";
import type { CategoryTreeNode, PagedResult, ProductFacetsDto, ProductSummary } from "@/lib/api-types";
import { formatNumberFa, rialToToman, tomanToRial } from "@/lib/money";
import { ProductCard } from "./ProductCard";

const SORT_OPTIONS = [
  { key: "newest", label: "جدیدترین" },
  { key: "discount", label: "بیشترین تخفیف" },
  { key: "price_asc", label: "ارزان‌ترین" },
  { key: "price_desc", label: "گران‌ترین" },
  { key: "rating", label: "محبوب‌ترین" }
];

export function ProductCatalogClient({
  initialProducts,
  categories,
  facets
}: {
  initialProducts: PagedResult<ProductSummary>;
  categories: CategoryTreeNode[];
  facets: ProductFacetsDto | null;
}) {
  const router = useRouter();
  const params = useSearchParams();

  const [q, setQ] = useState(params.get("q") || "");
  const [minToman, setMinToman] = useState(
    params.get("minPrice") ? String(rialToToman(Number(params.get("minPrice")))) : ""
  );
  const [maxToman, setMaxToman] = useState(
    params.get("maxPrice") ? String(rialToToman(Number(params.get("maxPrice")))) : ""
  );
  const [mobileFiltersOpen, setMobileFiltersOpen] = useState(false);

  const currentSort = params.get("sort") || "newest";
  const currentCat = params.get("categoryId") || "";
  const currentBrand = params.get("brandId") || "";
  const currentDiscount = params.get("hasDiscount") === "true";
  const currentInStock = params.get("inStock") === "true";
  const currentPage = Number(params.get("pageNumber") || "1");

  const applyFilter = (updates: Record<string, string | null>, resetPage = true) => {
    const next = new URLSearchParams(params.toString());
    Object.entries(updates).forEach(([k, v]) => {
      if (v === null || v === "") next.delete(k);
      else next.set(k, v);
    });
    if (resetPage) next.set("pageNumber", "1");
    router.push(`/products?${next.toString()}`);
  };

  const clearAll = () => {
    setQ("");
    setMinToman("");
    setMaxToman("");
    router.push("/products");
  };

  const activeChips: { label: string; onRemove: () => void }[] = [];
  if (params.get("q")) {
    activeChips.push({
      label: `جست‌وجو: ${params.get("q")}`,
      onRemove: () => {
        setQ("");
        applyFilter({ q: null });
      }
    });
  }
  if (currentCat) {
    const catName = categories.find((c) => String(c.categoryId) === currentCat)?.name || "دسته‌بندی";
    activeChips.push({ label: catName, onRemove: () => applyFilter({ categoryId: null }) });
  }
  if (currentBrand) {
    const brandName = facets?.brands.find((b) => String(b.brandId) === currentBrand)?.name || "برند";
    activeChips.push({ label: `برند: ${brandName}`, onRemove: () => applyFilter({ brandId: null }) });
  }
  if (currentInStock) {
    activeChips.push({ label: "فقط موجودها", onRemove: () => applyFilter({ inStock: null }) });
  }
  if (currentDiscount) {
    activeChips.push({ label: "تخفیف‌دار", onRemove: () => applyFilter({ hasDiscount: null }) });
  }
  if (params.get("minPrice") || params.get("maxPrice")) {
    activeChips.push({
      label: "محدودهٔ قیمت",
      onRemove: () => {
        setMinToman("");
        setMaxToman("");
        applyFilter({ minPrice: null, maxPrice: null });
      }
    });
  }

  const FilterPanel = (
    <div className="space-y-6">
      {/* Search inside filters */}
      <form
        onSubmit={(e) => {
          e.preventDefault();
          applyFilter({ q: q.trim() || null });
          setMobileFiltersOpen(false);
        }}
      >
        <div className="relative">
          <Search className="pointer-events-none absolute right-3.5 top-1/2 h-4 w-4 -translate-y-1/2 text-ink-faint" />
          <input
            value={q}
            onChange={(e) => setQ(e.target.value)}
            placeholder="جست‌وجو در نتایج..."
            className="input-field py-2.5 pr-10 text-xs"
          />
        </div>
      </form>

      {/* Switches: In Stock & Discount */}
      <div className="space-y-3 border-t border-line pt-5">
        <ToggleRow
          label="فقط کالاهای موجود"
          checked={currentInStock}
          onChange={(v) => applyFilter({ inStock: v ? "true" : null })}
        />
        <ToggleRow
          label="فقط پیشنهادهای تخفیف‌دار"
          checked={currentDiscount}
          onChange={(v) => applyFilter({ hasDiscount: v ? "true" : null })}
        />
      </div>

      {/* Categories */}
      <div className="border-t border-line pt-5">
        <div className="mb-3 text-xs font-extrabold text-ink">دسته‌بندی‌ها</div>
        <div className="flex flex-col gap-1">
          <button
            type="button"
            onClick={() => {
              applyFilter({ categoryId: null });
              setMobileFiltersOpen(false);
            }}
            className={`rounded-xl px-3 py-2 text-right text-xs transition ${
              !currentCat ? "bg-ink font-bold text-white" : "text-ink-muted hover:bg-surface-warm hover:text-ink"
            }`}
          >
            همهٔ دسته‌ها
          </button>
          {categories.map((cat) => (
            <div key={cat.categoryId}>
              <button
                type="button"
                onClick={() => {
                  applyFilter({ categoryId: String(cat.categoryId) });
                  setMobileFiltersOpen(false);
                }}
                className={`w-full rounded-xl px-3 py-2 text-right text-xs transition ${
                  currentCat === String(cat.categoryId)
                    ? "bg-ink font-bold text-white"
                    : "text-ink-muted hover:bg-surface-warm hover:text-ink"
                }`}
              >
                {cat.name}
              </button>
              {cat.children && cat.children.length > 0 && (
                <div className="mr-3 mt-1 space-y-0.5 border-r border-line pr-2">
                  {cat.children.map((sub) => (
                    <button
                      key={sub.categoryId}
                      type="button"
                      onClick={() => {
                        applyFilter({ categoryId: String(sub.categoryId) });
                        setMobileFiltersOpen(false);
                      }}
                      className={`block w-full rounded-lg px-2.5 py-1.5 text-right text-[11px] transition ${
                        currentCat === String(sub.categoryId)
                          ? "bg-brand-soft font-bold text-brand"
                          : "text-ink-muted hover:text-ink"
                      }`}
                    >
                      {sub.name}
                    </button>
                  ))}
                </div>
              )}
            </div>
          ))}
        </div>
      </div>

      {/* Brands from server facets */}
      {facets && facets.brands.length > 0 && (
        <div className="border-t border-line pt-5">
          <div className="mb-3 text-xs font-extrabold text-ink">برندها</div>
          <div className="max-h-52 space-y-1 overflow-y-auto">
            {facets.brands.map((b) => {
              const active = currentBrand === String(b.brandId);
              return (
                <button
                  key={b.brandId}
                  type="button"
                  onClick={() => {
                    applyFilter({ brandId: active ? null : String(b.brandId) });
                    setMobileFiltersOpen(false);
                  }}
                  className={`flex w-full items-center justify-between rounded-xl px-3 py-2 text-xs transition ${
                    active ? "bg-brand-soft font-bold text-brand" : "text-ink-muted hover:bg-surface-warm hover:text-ink"
                  }`}
                >
                  <span>{b.name}</span>
                  <span className="text-[11px] opacity-70 tabular-nums">{formatNumberFa(b.count)}</span>
                </button>
              );
            })}
          </div>
        </div>
      )}

      {/* Price Range in Toman */}
      <div className="border-t border-line pt-5">
        <div className="mb-3 text-xs font-extrabold text-ink">محدودهٔ قیمت (تومان)</div>
        <div className="grid grid-cols-2 gap-2">
          <input
            type="number"
            min="0"
            dir="ltr"
            value={minToman}
            onChange={(e) => setMinToman(e.target.value)}
            placeholder="از"
            className="input-field px-3 py-2 text-xs tabular-nums"
          />
          <input
            type="number"
            min="0"
            dir="ltr"
            value={maxToman}
            onChange={(e) => setMaxToman(e.target.value)}
            placeholder="تا"
            className="input-field px-3 py-2 text-xs tabular-nums"
          />
        </div>
        <button
          type="button"
          onClick={() => {
            applyFilter({
              minPrice: minToman ? String(tomanToRial(Number(minToman))) : null,
              maxPrice: maxToman ? String(tomanToRial(Number(maxToman))) : null
            });
            setMobileFiltersOpen(false);
          }}
          className="btn-secondary mt-2.5 w-full py-2 text-xs"
        >
          اعمال محدودهٔ قیمت
        </button>
      </div>

      {/* Turkey Promo Card inside sidebar */}
      <div className="rounded-2xl bg-brand-dark p-4 text-white">
        <div className="flex items-center gap-1.5 text-[11px] font-bold text-amber-300">
          <Globe className="h-3.5 w-3.5" />
          مدل دلخواهتان را پیدا نکردید؟
        </div>
        <p className="mt-1.5 text-xs leading-5 text-stone-300">
          لینک محصول را از ترندیول یا زارا بفرستید تا مستقیم برایتان بخریم.
        </p>
        <Link href="/turkey" className="mt-3 inline-block text-xs font-extrabold text-white underline">
          محاسبهٔ قیمت به تومان ←
        </Link>
      </div>
    </div>
  );

  return (
    <div className="mx-auto max-w-7xl px-4 py-8">
      {/* Breadcrumb & Header */}
      <div className="mb-6 flex flex-wrap items-end justify-between gap-4 border-b border-line pb-5">
        <div>
          <nav className="mb-2 flex items-center gap-1.5 text-xs text-ink-muted">
            <Link href="/" className="hover:text-ink">خانه</Link>
            <span>/</span>
            <span className="font-semibold text-ink">فروشگاه پوشاک و کفش</span>
          </nav>
          <h1 className="text-2xl font-black text-ink sm:text-3xl">کالکشن پوشاک، کفش و اکسسوری</h1>
        </div>
        <div className="text-xs font-semibold text-ink-muted tabular-nums">
          {formatNumberFa(initialProducts.totalCount)} کالا
        </div>
      </div>

      <div className="grid gap-8 lg:grid-cols-12">
        {/* Desktop Sticky Sidebar */}
        <aside className="hidden lg:col-span-3 lg:block">
          <div className="sticky top-32 rounded-2xl border border-line bg-white p-5">
            <div className="mb-4 flex items-center justify-between">
              <span className="flex items-center gap-2 text-sm font-black text-ink">
                <SlidersHorizontal className="h-4 w-4 text-brand" />
                فیلترها
              </span>
              {activeChips.length > 0 && (
                <button type="button" onClick={clearAll} className="text-[11px] font-bold text-brand hover:underline">
                  حذف همه
                </button>
              )}
            </div>
            {FilterPanel}
          </div>
        </aside>

        {/* Main Content */}
        <div className="lg:col-span-9">
          {/* Sort Bar & Mobile Filter Button (Digistyle style) */}
          <div className="mb-5 flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-line bg-surface-warm px-4 py-3">
            <div className="flex flex-wrap items-center gap-1.5">
              <button
                type="button"
                onClick={() => setMobileFiltersOpen(true)}
                className="inline-flex items-center gap-1.5 rounded-xl border border-line bg-white px-3 py-1.5 text-xs font-bold text-ink lg:hidden"
              >
                <SlidersHorizontal className="h-3.5 w-3.5 text-brand" />
                فیلترها
              </button>
              <span className="hidden items-center gap-1 text-xs font-bold text-ink-muted sm:inline-flex">
                <ArrowUpDown className="h-3.5 w-3.5" />
                مرتب‌سازی:
              </span>
              {SORT_OPTIONS.map((opt) => (
                <button
                  key={opt.key}
                  type="button"
                  onClick={() => applyFilter({ sort: opt.key })}
                  className={`rounded-full px-3 py-1.5 text-xs font-semibold transition ${
                    currentSort === opt.key
                      ? "bg-ink text-white"
                      : "text-ink-muted hover:bg-white hover:text-ink"
                  }`}
                >
                  {opt.label}
                </button>
              ))}
            </div>
          </div>

          {/* Active Chips */}
          {activeChips.length > 0 && (
            <div className="mb-5 flex flex-wrap items-center gap-2">
              {activeChips.map((chip) => (
                <span
                  key={chip.label}
                  className="inline-flex items-center gap-1.5 rounded-full border border-line bg-white px-3 py-1 text-xs font-semibold text-ink"
                >
                  {chip.label}
                  <button type="button" onClick={chip.onRemove} className="text-ink-muted hover:text-brand">
                    <X className="h-3.5 w-3.5" />
                  </button>
                </span>
              ))}
              <button type="button" onClick={clearAll} className="text-xs font-bold text-brand hover:underline">
                پاک کردن همه
              </button>
            </div>
          )}

          {/* Product Grid */}
          {initialProducts.items.length > 0 ? (
            <>
              <div className="grid grid-cols-2 gap-4 sm:grid-cols-3">
                {initialProducts.items.map((p) => (
                  <ProductCard key={p.productId} product={p} />
                ))}
              </div>

              {/* Pagination */}
              {initialProducts.totalPages > 1 && (
                <div className="mt-10 flex items-center justify-center gap-2">
                  <button
                    type="button"
                    disabled={!initialProducts.hasPrevious}
                    onClick={() => applyFilter({ pageNumber: String(currentPage - 1) }, false)}
                    className="btn-secondary px-4 py-2 text-xs"
                  >
                    <ChevronRight className="h-4 w-4" />
                    قبلی
                  </button>
                  <span className="px-4 text-xs font-bold text-ink-muted tabular-nums">
                    صفحه {formatNumberFa(initialProducts.pageNumber)} از {formatNumberFa(initialProducts.totalPages)}
                  </span>
                  <button
                    type="button"
                    disabled={!initialProducts.hasNext}
                    onClick={() => applyFilter({ pageNumber: String(currentPage + 1) }, false)}
                    className="btn-secondary px-4 py-2 text-xs"
                  >
                    بعدی
                    <ChevronLeft className="h-4 w-4" />
                  </button>
                </div>
              )}
            </>
          ) : (
            <div className="rounded-2xl border border-line bg-surface-warm p-12 text-center">
              <div className="text-base font-extrabold text-ink">محصولی با این فیلتر یافت نشد</div>
              <p className="mt-2 text-sm text-ink-muted">
                می‌توانید فیلترها را پاک کنید یا لینک محصول موردنظرتان را مستقیماً از سایت‌های ترکیه سفارش دهید.
              </p>
              <div className="mt-5 flex flex-wrap justify-center gap-3">
                <button type="button" onClick={clearAll} className="btn-secondary py-2.5 text-xs">
                  نمایش همهٔ کالاها
                </button>
                <Link href="/turkey" className="btn-primary py-2.5 text-xs">
                  <Globe className="h-4 w-4" />
                  سفارش با لینک از ترکیه
                </Link>
              </div>
            </div>
          )}
        </div>
      </div>

      {/* Mobile Filter Drawer */}
      {mobileFiltersOpen && (
        <div className="fixed inset-0 z-50 flex bg-black/50 lg:hidden">
          <div className="h-full w-full max-w-xs overflow-y-auto bg-white p-5 shadow-2xl">
            <div className="mb-4 flex items-center justify-between border-b border-line pb-3">
              <span className="text-sm font-black text-ink">فیلتر محصولات</span>
              <button type="button" onClick={() => setMobileFiltersOpen(false)} className="rounded-lg p-1 hover:bg-surface-subtle">
                <X className="h-5 w-5" />
              </button>
            </div>
            {FilterPanel}
          </div>
          <div className="flex-1" onClick={() => setMobileFiltersOpen(false)} />
        </div>
      )}
    </div>
  );
}

function ToggleRow({
  label,
  checked,
  onChange
}: {
  label: string;
  checked: boolean;
  onChange: (next: boolean) => void;
}) {
  return (
    <label className="flex cursor-pointer items-center justify-between gap-3 text-xs font-semibold text-ink">
      <span>{label}</span>
      <button
        type="button"
        role="switch"
        aria-checked={checked}
        onClick={() => onChange(!checked)}
        className={`relative h-5 w-9 rounded-full transition ${checked ? "bg-brand" : "bg-line"}`}
      >
        <span
          className={`absolute top-0.5 h-4 w-4 rounded-full bg-white shadow transition ${
            checked ? "right-4" : "right-0.5"
          }`}
        />
      </button>
    </label>
  );
}
