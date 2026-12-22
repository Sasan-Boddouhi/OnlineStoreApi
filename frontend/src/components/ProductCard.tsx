import Link from "next/link";
import { ShoppingBag } from "lucide-react";
import type { ProductSummary } from "@/lib/api-types";
import { formatNumberFa, formatToman } from "@/lib/money";

export function ProductCard({ product }: { product: ProductSummary }) {
  const hasDiscount = Boolean(
    product.maxDiscountPercent &&
      product.minCompareAtPrice &&
      product.minPrice &&
      product.minCompareAtPrice > product.minPrice
  );

  return (
    <Link
      href={`/products/${product.slug}`}
      className="group card flex flex-col overflow-hidden transition hover:-translate-y-0.5 hover:border-ink/20"
    >
      <div className="relative aspect-[3/4] w-full overflow-hidden bg-surface-subtle">
        {product.primaryImageUrl ? (
          <img
            src={product.primaryImageUrl}
            alt={product.name}
            className="h-full w-full object-cover transition duration-500 group-hover:scale-105"
          />
        ) : (
          <div className="flex h-full w-full flex-col items-center justify-center gap-2 text-ink-faint">
            <ShoppingBag className="h-8 w-8 stroke-[1.5]" />
            <span className="text-xs">بدون تصویر</span>
          </div>
        )}

        <div className="absolute right-3 top-3 flex flex-col gap-1.5">
          {hasDiscount && (
            <span className="badge bg-brand text-white tabular-nums">
              {formatNumberFa(product.maxDiscountPercent)}٪ تخفیف
            </span>
          )}
          {!product.inStock && (
            <span className="badge bg-stone-800/85 text-white">ناموجود</span>
          )}
        </div>
      </div>

      <div className="flex flex-1 flex-col gap-2 p-4">
        <div className="flex items-center justify-between gap-2 text-[11px] text-ink-muted">
          <span className="truncate">{product.brandName || product.categoryName || "پوشاک"}</span>
        </div>
        <h3 className="line-clamp-2 text-sm font-semibold leading-6 text-ink group-hover:text-brand">
          {product.name}
        </h3>
        <div className="mt-auto pt-2">
          {product.minPrice ? (
            <div className="flex flex-wrap items-baseline justify-between gap-1">
              <span className="text-sm font-extrabold text-ink tabular-nums">
                {formatToman(product.minPrice)}
              </span>
              {hasDiscount && (
                <span className="text-xs text-ink-faint line-through tabular-nums">
                  {formatToman(product.minCompareAtPrice, false)}
                </span>
              )}
            </div>
          ) : (
            <span className="text-xs text-ink-faint">به‌زودی</span>
          )}
        </div>
      </div>
    </Link>
  );
}
