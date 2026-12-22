"use client";

import Link from "next/link";
import { Eye, Heart, ShoppingBag } from "lucide-react";
import type { ProductSummary } from "@/lib/api-types";
import { formatNumberFa, formatToman } from "@/lib/money";
import { useApp } from "./AppProvider";

export function ProductCard({
  product,
  compact = false
}: {
  product: ProductSummary;
  compact?: boolean;
}) {
  const { wishlistIds, toggleWishlist, openQuickView } = useApp();

  const hasDiscount = Boolean(
    product.maxDiscountPercent &&
      product.minCompareAtPrice &&
      product.minPrice &&
      product.minCompareAtPrice > product.minPrice
  );

  const liked = wishlistIds.has(product.productId);
  const secondaryImage = product.images?.find(
    (img) => img.url && img.url !== product.primaryImageUrl
  )?.url;

  const quickSizes = (product.variants || [])
    .filter((v) => (v.listings?.[0]?.availableQuantity ?? 0) > 0)
    .slice(0, 4);

  return (
    <div className="group relative flex flex-col overflow-hidden rounded-2xl border border-line/80 bg-white transition duration-300 hover:border-ink/25 hover:shadow-editorial">
      {/* 3:4 Editorial Fashion Image Stage */}
      <div className="relative aspect-[3/4] w-full overflow-hidden bg-surface-subtle">
        <Link href={`/products/${product.slug}`} className="block h-full w-full">
          {product.primaryImageUrl ? (
            <>
              <img
                src={product.primaryImageUrl}
                alt={product.name}
                className={`h-full w-full object-cover transition duration-500 ${
                  secondaryImage ? "group-hover:opacity-0" : "group-hover:scale-105"
                }`}
              />
              {secondaryImage && (
                <img
                  src={secondaryImage}
                  alt={product.name}
                  className="absolute inset-0 h-full w-full object-cover opacity-0 transition duration-500 group-hover:scale-105 group-hover:opacity-100"
                />
              )}
            </>
          ) : (
            <div className="flex h-full w-full flex-col items-center justify-center gap-2 text-ink-faint">
              <ShoppingBag className="h-8 w-8 stroke-[1.3]" />
              <span className="text-xs">بدون تصویر</span>
            </div>
          )}
        </Link>

        {/* Top-Right Badges */}
        <div className="pointer-events-none absolute right-2.5 top-2.5 flex flex-col gap-1.5">
          {hasDiscount && (
            <span className="inline-flex items-center justify-center rounded-lg bg-brand px-2 py-0.5 text-[11px] font-black text-white shadow-sm tabular-nums">
              {formatNumberFa(product.maxDiscountPercent)}٪
            </span>
          )}
          {!product.inStock && (
            <span className="inline-flex items-center justify-center rounded-lg bg-ink/80 px-2 py-0.5 text-[10px] font-bold text-white">
              ناموجود
            </span>
          )}
        </div>

        {/* Top-Left Interactive Icons (Wishlist + Quick View) */}
        <div className="absolute left-2.5 top-2.5 flex flex-col gap-1.5">
          <button
            type="button"
            onClick={(e) => {
              e.preventDefault();
              void toggleWishlist(product.productId);
            }}
            className={`flex h-8 w-8 items-center justify-center rounded-full bg-white/90 shadow-sm backdrop-blur-sm transition hover:scale-105 ${
              liked ? "text-brand" : "text-ink-muted hover:text-ink"
            }`}
            aria-label="افزودن به علاقه‌مندی‌ها"
          >
            <Heart className={`h-4 w-4 ${liked ? "fill-brand" : ""}`} />
          </button>
          <button
            type="button"
            onClick={(e) => {
              e.preventDefault();
              openQuickView(product);
            }}
            className="flex h-8 w-8 items-center justify-center rounded-full bg-white/90 text-ink-muted opacity-0 shadow-sm backdrop-blur-sm transition duration-200 hover:scale-105 hover:text-ink group-hover:opacity-100"
            aria-label="مشاهده سریع"
            title="مشاهده سریع و انتخاب سایز"
          >
            <Eye className="h-4 w-4" />
          </button>
        </div>

        {/* Bottom Hover Quick-Size / Quick-View Bar (Signature Digistyle UX) */}
        {product.inStock && !compact && (
          <div className="absolute inset-x-2.5 bottom-2.5 translate-y-3 opacity-0 transition duration-200 group-hover:translate-y-0 group-hover:opacity-100">
            <button
              type="button"
              onClick={() => openQuickView(product)}
              className="w-full rounded-xl bg-white/95 px-3 py-2 text-center text-[11px] font-bold text-ink shadow-md backdrop-blur-md transition hover:bg-ink hover:text-white"
            >
              {quickSizes.length > 0 ? (
                <span className="flex items-center justify-center gap-1.5">
                  <span className="text-ink-muted group-hover:text-inherit">سایزها:</span>
                  {quickSizes.map((s) => (
                    <span key={s.variantId} className="rounded border border-line/80 px-1.5 py-0.5 text-[10px]">
                      {s.name || "تک"}
                    </span>
                  ))}
                </span>
              ) : (
                "انتخاب سریع سایز و افزودن به سبد"
              )}
            </button>
          </div>
        )}
      </div>

      {/* Product Typography & Pricing */}
      <Link href={`/products/${product.slug}`} className="flex flex-1 flex-col gap-1.5 p-3.5">
        <div className="flex items-center justify-between gap-2">
          <span className="truncate text-[11px] font-bold tracking-wide text-ink-muted">
            {product.brandName || product.categoryName || "کالکشن جدید"}
          </span>
          {product.inStock && (
            <span className="hidden text-[10px] font-semibold text-emerald-700 sm:inline">موجود</span>
          )}
        </div>

        <h3 className="line-clamp-2 min-h-[2.6rem] text-[13px] font-semibold leading-5 text-ink transition group-hover:text-brand">
          {product.name}
        </h3>

        <div className="mt-auto border-t border-line/60 pt-2.5">
          {product.minPrice ? (
            <div className="flex flex-wrap items-baseline justify-between gap-1">
              <span className="text-sm font-black text-ink tabular-nums">
                {formatToman(product.minPrice)}
              </span>
              {hasDiscount && (
                <span className="text-[11px] text-ink-faint line-through tabular-nums">
                  {formatToman(product.minCompareAtPrice, false)}
                </span>
              )}
            </div>
          ) : (
            <span className="text-xs text-ink-faint">به‌زودی</span>
          )}
        </div>
      </Link>
    </div>
  );
}
