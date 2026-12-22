"use client";

import Link from "next/link";
import { useState } from "react";
import { ArrowLeft, ShoppingBag } from "lucide-react";
import type { CategoryTreeNode, ProductSummary } from "@/lib/api-types";
import { ProductCard } from "./ProductCard";

export function TabbedNewArrivals({
  products,
  categories
}: {
  products: ProductSummary[];
  categories: CategoryTreeNode[];
}) {
  const [activeCatId, setActiveCatId] = useState<number | null>(null);

  const visible = activeCatId
    ? products.filter((p) => p.categoryId === activeCatId)
    : products;

  return (
    <section className="mx-auto mt-16 max-w-7xl px-4">
      <div className="mb-6 flex flex-wrap items-end justify-between gap-4">
        <div>
          <span className="text-[11px] font-extrabold tracking-widest text-brand">NEW ARRIVALS</span>
          <h2 className="mt-1 text-2xl font-black text-ink sm:text-3xl">تازه‌ترین‌های آمادهٔ ارسال</h2>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <button
            type="button"
            onClick={() => setActiveCatId(null)}
            className={`rounded-full px-4 py-1.5 text-xs font-bold transition ${
              activeCatId === null
                ? "bg-ink text-white"
                : "border border-line bg-white text-ink-muted hover:border-ink hover:text-ink"
            }`}
          >
            همه
          </button>
          {categories.slice(0, 4).map((cat) => (
            <button
              key={cat.categoryId}
              type="button"
              onClick={() => setActiveCatId(cat.categoryId)}
              className={`rounded-full px-4 py-1.5 text-xs font-bold transition ${
                activeCatId === cat.categoryId
                  ? "bg-ink text-white"
                  : "border border-line bg-white text-ink-muted hover:border-ink hover:text-ink"
              }`}
            >
              {cat.name}
            </button>
          ))}
          <Link
            href="/products"
            className="mr-2 inline-flex items-center gap-1 text-xs font-extrabold text-brand hover:underline"
          >
            مشاهدهٔ همه
            <ArrowLeft className="h-3.5 w-3.5" />
          </Link>
        </div>
      </div>

      {visible.length > 0 ? (
        <div className="grid grid-cols-2 gap-4 sm:grid-cols-3 lg:grid-cols-4">
          {visible.slice(0, 8).map((p) => (
            <ProductCard key={p.productId} product={p} />
          ))}
        </div>
      ) : (
        <div className="rounded-2xl border border-line bg-surface-warm p-12 text-center">
          <ShoppingBag className="mx-auto h-10 w-10 text-ink-faint" />
          <p className="mt-3 text-sm font-bold text-ink">در این دسته فعلاً محصول جدیدی نیست</p>
          <div className="mt-4 flex justify-center gap-2">
            {activeCatId !== null && (
              <button type="button" onClick={() => setActiveCatId(null)} className="btn-secondary py-2 text-xs">
                نمایش همهٔ محصولات
              </button>
            )}
            <Link href="/turkey" className="btn-primary py-2 text-xs">
              سفارش با لینک از ترکیه
            </Link>
          </div>
        </div>
      )}
    </section>
  );
}
