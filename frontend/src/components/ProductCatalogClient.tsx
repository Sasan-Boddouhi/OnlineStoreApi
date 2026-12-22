"use client";

import { useRouter, useSearchParams } from "next/navigation";
import { useState } from "react";
import { Filter, Search } from "lucide-react";
import type { CategoryTreeNode, PagedResult, ProductSummary } from "@/lib/api-types";
import { ProductCard } from "./ProductCard";

export function ProductCatalogClient({
  initialProducts,
  categories
}: {
  initialProducts: PagedResult<ProductSummary>;
  categories: CategoryTreeNode[];
}) {
  const router = useRouter();
  const params = useSearchParams();
  const [q, setQ] = useState(params.get("q") || "");

  const currentSort = params.get("sort") || "newest";
  const currentCat = params.get("categoryId") || "";
  const currentDiscount = params.get("hasDiscount") === "true";

  const applyFilter = (updates: Record<string, string | null>) => {
    const next = new URLSearchParams(params.toString());
    Object.entries(updates).forEach(([k, v]) => {
      if (v === null || v === "") next.delete(k);
      else next.set(k, v);
    });
    next.set("pageNumber", "1");
    router.push(`/products?${next.toString()}`);
  };

  return (
    <div className="mx-auto max-w-7xl px-4 py-8 sm:py-10">
      <div className="mb-8 flex flex-wrap items-center justify-between gap-4">
        <div>
          <h1 className="text-2xl font-black text-ink">فروشگاه پوشاک و کفش</h1>
          <p className="mt-1 text-sm text-ink-muted">
            {initialProducts.totalCount} کالا یافت شد
          </p>
        </div>

        <form
          onSubmit={(e) => {
            e.preventDefault();
            applyFilter({ q: q.trim() || null });
          }}
          className="flex w-full gap-2 sm:w-auto"
        >
          <div className="relative flex-1 sm:w-64">
            <Search className="pointer-events-none absolute right-3 top-1/2 h-4 w-4 -translate-y-1/2 text-ink-faint" />
            <input
              value={q}
              onChange={(e) => setQ(e.target.value)}
              placeholder="نام، برند، کد یا بارکد..."
              className="input-field pr-9"
            />
          </div>
          <button type="submit" className="btn-dark px-4">جست‌وجو</button>
        </form>
      </div>

      <div className="grid gap-6 lg:grid-cols-12">
        {/* Sidebar Filters */}
        <aside className="lg:col-span-3">
          <div className="card space-y-5 p-5">
            <div className="flex items-center gap-2 text-sm font-extrabold text-ink">
              <Filter className="h-4 w-4 text-brand" />
              فیلترها
            </div>

            <div>
              <div className="mb-2 text-xs font-bold text-ink-muted">دسته‌بندی</div>
              <div className="flex flex-col gap-1">
                <button
                  type="button"
                  onClick={() => applyFilter({ categoryId: null })}
                  className={`rounded-lg px-3 py-2 text-right text-xs transition ${
                    !currentCat ? "bg-brand-soft font-bold text-brand" : "text-ink hover:bg-surface-subtle"
                  }`}
                >
                  همهٔ دسته‌ها
                </button>
                {categories.map((cat) => (
                  <button
                    key={cat.categoryId}
                    type="button"
                    onClick={() => applyFilter({ categoryId: String(cat.categoryId) })}
                    className={`rounded-lg px-3 py-2 text-right text-xs transition ${
                      currentCat === String(cat.categoryId)
                        ? "bg-brand-soft font-bold text-brand"
                        : "text-ink hover:bg-surface-subtle"
                    }`}
                  >
                    {cat.categoryName}
                  </button>
                ))}
              </div>
            </div>

            <div className="border-t border-line pt-4">
              <label className="flex cursor-pointer items-center gap-2 text-xs font-semibold text-ink">
                <input
                  type="checkbox"
                  checked={currentDiscount}
                  onChange={(e) => applyFilter({ hasDiscount: e.target.checked ? "true" : null })}
                  className="h-4 w-4 accent-brand"
                />
                فقط کالاهای تخفیف‌دار
              </label>
            </div>

            <div className="border-t border-line pt-4">
              <label className="mb-1.5 block text-xs font-bold text-ink-muted">مرتب‌سازی</label>
              <select
                value={currentSort}
                onChange={(e) => applyFilter({ sort: e.target.value })}
                className="input-field text-xs"
              >
                <option value="newest">جدیدترین</option>
                <option value="price_asc">ارزان‌ترین</option>
                <option value="price_desc">گران‌ترین</option>
                <option value="discount">بیشترین تخفیف</option>
                <option value="rating">محبوب‌ترین</option>
              </select>
            </div>
          </div>
        </aside>

        {/* Product Grid */}
        <div className="lg:col-span-9">
          {initialProducts.items.length > 0 ? (
            <div className="grid grid-cols-2 gap-4 sm:grid-cols-3">
              {initialProducts.items.map((p) => (
                <ProductCard key={p.productId} product={p} />
              ))}
            </div>
          ) : (
            <div className="card p-12 text-center text-sm text-ink-muted">
              محصولی با این فیلتر یافت نشد.
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
