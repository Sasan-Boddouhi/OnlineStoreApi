"use client";

import { useState } from "react";
import { Check, Loader2, ShoppingBag } from "lucide-react";
import type { ProductSummary } from "@/lib/api-types";
import { apiRequest, ApiError } from "@/lib/client-api";
import { formatNumberFa, formatToman } from "@/lib/money";
import { useApp } from "./AppProvider";

export function ProductDetailClient({ product }: { product: ProductSummary }) {
  const { refreshCart } = useApp();
  const variants = product.variants || [];
  const [selectedVariantId, setSelectedVariantId] = useState(variants[0]?.variantId || 0);
  const [activeImage, setActiveImage] = useState(
    product.primaryImageUrl || product.images?.[0]?.imageUrl || ""
  );
  const [adding, setAdding] = useState(false);
  const [feedback, setFeedback] = useState<{ ok: boolean; text: string } | null>(null);

  const selectedVariant = variants.find((v) => v.variantId === selectedVariantId) || variants[0];
  const bestListing = selectedVariant?.listings?.[0];

  const handleAddToCart = async () => {
    if (!bestListing) return;
    setAdding(true);
    setFeedback(null);
    try {
      await apiRequest("/api/v1/carts/items", {
        method: "POST",
        body: JSON.stringify({ listingId: bestListing.listingId, quantity: 1 })
      });
      await refreshCart();
      setFeedback({ ok: true, text: "به سبد خرید اضافه شد." });
    } catch (err) {
      setFeedback({ ok: false, text: err instanceof ApiError ? err.message : "خطا در افزودن به سبد" });
    } finally {
      setAdding(false);
    }
  };

  return (
    <div className="mx-auto max-w-7xl px-4 py-8 sm:py-12">
      <div className="grid gap-8 lg:grid-cols-12">
        {/* Gallery */}
        <div className="lg:col-span-5">
          <div className="card overflow-hidden bg-surface-subtle">
            <div className="aspect-[3/4] w-full">
              {activeImage ? (
                <img src={activeImage} alt={product.name} className="h-full w-full object-cover" />
              ) : (
                <div className="flex h-full items-center justify-center text-ink-faint">
                  <ShoppingBag className="h-14 w-14 stroke-[1.2]" />
                </div>
              )}
            </div>
          </div>
          {product.images && product.images.length > 1 && (
            <div className="mt-3 flex gap-2 overflow-x-auto pb-1">
              {product.images.map((img) => (
                <button
                  key={img.imageId}
                  type="button"
                  onClick={() => setActiveImage(img.imageUrl)}
                  className={`h-16 w-16 shrink-0 overflow-hidden rounded-xl border ${
                    activeImage === img.imageUrl ? "border-brand ring-2 ring-brand/20" : "border-line"
                  }`}
                >
                  <img src={img.imageUrl} alt="" className="h-full w-full object-cover" />
                </button>
              ))}
            </div>
          )}
        </div>

        {/* Info & Purchase */}
        <div className="space-y-6 lg:col-span-7">
          <div className="card p-6 sm:p-8">
            <div className="text-xs font-semibold text-brand">
              {product.brandName || product.categoryName || "پوشاک و کفش"}
            </div>
            <h1 className="mt-2 text-2xl font-black text-ink sm:text-3xl">{product.name}</h1>
            {product.shortDescription && (
              <p className="mt-3 text-sm leading-7 text-ink-muted">{product.shortDescription}</p>
            )}

            {/* Variants */}
            {variants.length > 0 && (
              <div className="mt-6">
                <div className="mb-2 text-xs font-bold text-ink">انتخاب سایز / تنوع:</div>
                <div className="flex flex-wrap gap-2">
                  {variants.map((v) => {
                    const available = (v.listings?.length || 0) > 0;
                    return (
                      <button
                        key={v.variantId}
                        type="button"
                        onClick={() => {
                          setSelectedVariantId(v.variantId);
                          const variantImg = product.images?.find((i) => i.variantId === v.variantId);
                          if (variantImg) setActiveImage(variantImg.imageUrl);
                        }}
                        className={`rounded-xl border px-4 py-2 text-xs font-semibold transition ${
                          selectedVariantId === v.variantId
                            ? "border-brand bg-brand-soft text-brand"
                            : available
                              ? "border-line bg-white text-ink hover:border-ink/30"
                              : "border-line bg-surface-subtle text-ink-faint line-through"
                        }`}
                      >
                        {v.name || v.sku || "پیش‌فرض"}
                      </button>
                    );
                  })}
                </div>
              </div>
            )}

            {/* Price & CTA */}
            <div className="mt-8 border-t border-line pt-6">
              {bestListing ? (
                <div className="flex flex-wrap items-center justify-between gap-4">
                  <div>
                    <div className="text-xs text-ink-muted">
                      قیمت نهایی ({formatNumberFa(bestListing.availableQuantity)} عدد موجود)
                    </div>
                    <div className="mt-1 flex items-baseline gap-2.5">
                      <span className="text-2xl font-black text-ink tabular-nums">
                        {formatToman(bestListing.price)}
                      </span>
                      {bestListing.compareAtPrice && bestListing.compareAtPrice > bestListing.price && (
                        <span className="text-sm text-ink-faint line-through tabular-nums">
                          {formatToman(bestListing.compareAtPrice)}
                        </span>
                      )}
                    </div>
                  </div>
                  <button
                    type="button"
                    onClick={handleAddToCart}
                    disabled={adding}
                    className="btn-primary min-w-48 py-3.5"
                  >
                    {adding ? <Loader2 className="h-4 w-4 animate-spin" /> : <ShoppingBag className="h-4 w-4" />}
                    افزودن به سبد خرید
                  </button>
                </div>
              ) : (
                <div className="rounded-xl bg-surface-subtle p-4 text-sm text-ink-muted">
                  این تنوع در حال حاضر ناموجود است.
                </div>
              )}

              {feedback && (
                <div
                  className={`mt-4 flex items-center gap-2 rounded-xl px-4 py-2.5 text-xs font-semibold ${
                    feedback.ok ? "bg-emerald-50 text-emerald-800" : "bg-red-50 text-red-700"
                  }`}
                >
                  {feedback.ok && <Check className="h-4 w-4" />}
                  {feedback.text}
                </div>
              )}
            </div>
          </div>

          {(product.fullDescription || product.description) && (
            <div className="card p-6">
              <h2 className="mb-3 text-base font-extrabold text-ink">توضیحات محصول</h2>
              <p className="whitespace-pre-line text-sm leading-8 text-ink-muted">
                {product.fullDescription || product.description}
              </p>
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
