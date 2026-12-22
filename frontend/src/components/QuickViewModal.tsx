"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { ArrowLeft, Heart, Loader2, ShoppingBag, X } from "lucide-react";
import type { ProductSummary } from "@/lib/api-types";
import { ApiError, apiRequest } from "@/lib/client-api";
import { formatNumberFa, formatToman } from "@/lib/money";
import { useApp } from "./AppProvider";

export function QuickViewModal() {
  const {
    quickViewProduct,
    closeQuickView,
    refreshCart,
    openCartDrawer,
    wishlistIds,
    toggleWishlist,
    showToast
  } = useApp();

  const [fullProduct, setFullProduct] = useState<ProductSummary | null>(null);
  const [selectedVariantId, setSelectedVariantId] = useState<number>(0);
  const [loading, setLoading] = useState(false);
  const [adding, setAdding] = useState(false);

  useEffect(() => {
    if (!quickViewProduct) {
      setFullProduct(null);
      return;
    }
    setFullProduct(quickViewProduct);
    setSelectedVariantId(quickViewProduct.variants?.[0]?.variantId || 0);

    // Fetch full variant/listing detail by slug if variants missing
    if (!quickViewProduct.variants || quickViewProduct.variants.length === 0) {
      setLoading(true);
      apiRequest<ProductSummary>(`/api/v1/products/by-slug/${encodeURIComponent(quickViewProduct.slug)}`)
        .then((p) => {
          setFullProduct(p);
          setSelectedVariantId(p.variants?.[0]?.variantId || 0);
        })
        .catch(() => {})
        .finally(() => setLoading(false));
    }
  }, [quickViewProduct]);

  if (!quickViewProduct || !fullProduct) return null;

  const variants = fullProduct.variants || [];
  const selectedVariant = variants.find((v) => v.variantId === selectedVariantId) || variants[0];
  const listing = selectedVariant?.listings?.[0];
  const liked = wishlistIds.has(fullProduct.productId);

  const handleAdd = async () => {
    if (!listing) return;
    setAdding(true);
    try {
      await apiRequest("/api/v1/carts/items", {
        method: "POST",
        body: JSON.stringify({ listingId: listing.listingId, quantity: 1 })
      });
      await refreshCart();
      closeQuickView();
      openCartDrawer();
      showToast("محصول به سبد خرید اضافه شد.");
    } catch (e) {
      showToast(e instanceof ApiError ? e.message : "خطا در افزودن به سبد خرید", "err");
    } finally {
      setAdding(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/55 p-4 backdrop-blur-[2px] animate-fade-in">
      <div className="absolute inset-0" onClick={closeQuickView} />
      <div className="animate-slide-up relative z-10 grid w-full max-w-3xl overflow-hidden rounded-2xl bg-white shadow-editorial-lg md:grid-cols-12">
        <button
          type="button"
          onClick={closeQuickView}
          className="absolute left-4 top-4 z-20 flex h-9 w-9 items-center justify-center rounded-full bg-white/90 text-ink shadow hover:bg-white"
          aria-label="بستن"
        >
          <X className="h-4 w-4" />
        </button>

        {/* Image */}
        <div className="relative aspect-[3/4] bg-surface-subtle md:col-span-5 md:aspect-auto">
          {fullProduct.primaryImageUrl ? (
            <img src={fullProduct.primaryImageUrl} alt={fullProduct.name} className="h-full w-full object-cover" />
          ) : (
            <div className="flex h-full min-h-[280px] items-center justify-center text-ink-faint">
              <ShoppingBag className="h-12 w-12 stroke-[1.2]" />
            </div>
          )}
        </div>

        {/* Details */}
        <div className="flex flex-col p-6 md:col-span-7">
          <div className="text-[11px] font-bold uppercase tracking-widest text-brand">
            {fullProduct.brandName || fullProduct.categoryName || "فروشگاه پوشاک"}
          </div>
          <h3 className="mt-1.5 text-xl font-black leading-snug text-ink">{fullProduct.name}</h3>
          {fullProduct.shortDescription && (
            <p className="mt-2 line-clamp-2 text-xs leading-6 text-ink-muted">{fullProduct.shortDescription}</p>
          )}

          {/* Price */}
          <div className="mt-4 flex items-baseline gap-3 border-y border-line py-3.5 tabular-nums">
            <span className="text-xl font-black text-ink">
              {formatToman(listing?.price ?? fullProduct.minPrice)}
            </span>
            {(listing?.compareAtPrice ?? fullProduct.minCompareAtPrice) &&
              (listing?.compareAtPrice ?? fullProduct.minCompareAtPrice ?? 0) > (listing?.price ?? fullProduct.minPrice ?? 0) && (
                <span className="text-sm text-ink-faint line-through">
                  {formatToman(listing?.compareAtPrice ?? fullProduct.minCompareAtPrice)}
                </span>
              )}
          </div>

          {/* Variants / Sizes */}
          <div className="mt-4 flex-1">
            {loading ? (
              <div className="flex items-center gap-2 py-4 text-xs text-ink-muted">
                <Loader2 className="h-4 w-4 animate-spin" />
                در حال دریافت سایزهای موجود...
              </div>
            ) : variants.length > 0 ? (
              <div>
                <div className="mb-2 flex items-center justify-between text-xs">
                  <span className="font-bold text-ink">انتخاب سایز / رنگ</span>
                  {listing && (
                    <span className="text-ink-muted tabular-nums">
                      {formatNumberFa(listing.availableQuantity)} عدد موجود
                    </span>
                  )}
                </div>
                <div className="flex flex-wrap gap-2">
                  {variants.map((v) => {
                    const avail = (v.listings?.[0]?.availableQuantity ?? 0) > 0;
                    const active = v.variantId === selectedVariant?.variantId;
                    return (
                      <button
                        key={v.variantId}
                        type="button"
                        onClick={() => setSelectedVariantId(v.variantId)}
                        className={`min-w-12 rounded-xl border px-3.5 py-2 text-xs font-bold transition ${
                          active
                            ? "border-ink bg-ink text-white"
                            : avail
                              ? "border-line bg-white text-ink hover:border-ink"
                              : "border-line bg-surface-subtle text-ink-faint line-through"
                        }`}
                      >
                        {v.name || v.sku || "تک‌سایز"}
                      </button>
                    );
                  })}
                </div>
              </div>
            ) : null}
          </div>

          {/* Actions */}
          <div className="mt-6 flex items-center gap-2.5">
            <button
              type="button"
              disabled={adding || !listing || listing.availableQuantity <= 0}
              onClick={handleAdd}
              className="btn-primary flex-1 py-3.5"
            >
              {adding ? <Loader2 className="h-4 w-4 animate-spin" /> : <ShoppingBag className="h-4 w-4" />}
              افزودن به سبد خرید
            </button>
            <button
              type="button"
              onClick={() => toggleWishlist(fullProduct.productId)}
              className={`flex h-12 w-12 items-center justify-center rounded-xl border transition ${
                liked ? "border-brand bg-brand-soft text-brand" : "border-line text-ink hover:border-ink"
              }`}
              aria-label="علاقه‌مندی"
            >
              <Heart className={`h-5 w-5 ${liked ? "fill-brand" : ""}`} />
            </button>
          </div>

          <Link
            href={`/products/${fullProduct.slug}`}
            onClick={closeQuickView}
            className="mt-3 inline-flex items-center justify-center gap-1.5 text-xs font-bold text-ink-muted transition hover:text-brand"
          >
            مشاهدهٔ صفحه کامل و راهنمای سایز
            <ArrowLeft className="h-3.5 w-3.5" />
          </Link>
        </div>
      </div>
    </div>
  );
}
