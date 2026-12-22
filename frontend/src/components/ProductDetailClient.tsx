"use client";

import Link from "next/link";
import { useState } from "react";
import {
  Check,
  Heart,
  Loader2,
  RotateCcw,
  Ruler,
  Share2,
  ShieldCheck,
  ShoppingBag,
  Truck,
  X,
  ZoomIn
} from "lucide-react";
import type { ProductSummary } from "@/lib/api-types";
import { apiRequest, ApiError } from "@/lib/client-api";
import { formatNumberFa, formatToman } from "@/lib/money";
import { useApp } from "./AppProvider";

export function ProductDetailClient({ product }: { product: ProductSummary }) {
  const { refreshCart, openCartDrawer, wishlistIds, toggleWishlist, showToast } = useApp();
  const variants = product.variants || [];
  const [selectedVariantId, setSelectedVariantId] = useState(variants[0]?.variantId || 0);
  const [activeImage, setActiveImage] = useState(
    product.primaryImageUrl || product.images?.[0]?.url || ""
  );
  const [adding, setAdding] = useState(false);
  const [sizeGuideOpen, setSizeGuideOpen] = useState(false);
  const [lightboxOpen, setLightboxOpen] = useState(false);
  const [activeTab, setActiveTab] = useState<"desc" | "specs" | "shipping">("desc");

  const selectedVariant = variants.find((v) => v.variantId === selectedVariantId) || variants[0];
  const bestListing = selectedVariant?.listings?.[0];
  const liked = wishlistIds.has(product.productId);

  const hasDiscount = Boolean(
    bestListing?.compareAtPrice && bestListing.compareAtPrice > bestListing.price
  );
  const savingsRial = hasDiscount && bestListing?.compareAtPrice
    ? bestListing.compareAtPrice - bestListing.price
    : 0;

  const handleAddToCart = async () => {
    if (!bestListing) return;
    setAdding(true);
    try {
      await apiRequest("/api/v1/carts/items", {
        method: "POST",
        body: JSON.stringify({ listingId: bestListing.listingId, quantity: 1 })
      });
      await refreshCart();
      openCartDrawer();
      showToast("محصول به سبد خرید اضافه شد.");
    } catch (err) {
      showToast(err instanceof ApiError ? err.message : "خطا در افزودن به سبد خرید", "err");
    } finally {
      setAdding(false);
    }
  };

  const handleShare = async () => {
    try {
      await navigator.clipboard.writeText(window.location.href);
      showToast("لینک محصول کپی شد.");
    } catch {
      // ignore
    }
  };

  return (
    <div className="mx-auto max-w-7xl px-4 py-8 sm:py-10">
      {/* Breadcrumb */}
      <nav className="mb-6 flex flex-wrap items-center gap-1.5 text-xs text-ink-muted">
        <Link href="/" className="hover:text-ink">خانه</Link>
        <span>/</span>
        <Link href="/products" className="hover:text-ink">فروشگاه</Link>
        {product.categoryName && (
          <>
            <span>/</span>
            <Link href={`/products?categoryId=${product.categoryId}`} className="hover:text-ink">
              {product.categoryName}
            </Link>
          </>
        )}
        <span>/</span>
        <span className="font-semibold text-ink">{product.name}</span>
      </nav>

      <div className="grid gap-10 lg:grid-cols-12">
        {/* Right Column: Editorial Gallery */}
        <div className="lg:col-span-6">
          <div className="flex flex-col-reverse gap-3 sm:flex-row">
            {/* Vertical Thumbnail Rail */}
            {product.images && product.images.length > 1 && (
              <div className="flex gap-2 overflow-x-auto sm:w-20 sm:flex-col">
                {product.images.map((img) => (
                  <button
                    key={img.productImageId}
                    type="button"
                    onClick={() => setActiveImage(img.url)}
                    className={`aspect-[3/4] w-16 shrink-0 overflow-hidden rounded-xl border transition sm:w-20 ${
                      activeImage === img.url
                        ? "border-ink ring-2 ring-ink/15"
                        : "border-line opacity-75 hover:opacity-100"
                    }`}
                  >
                    <img src={img.url} alt={img.alt || ""} className="h-full w-full object-cover" />
                  </button>
                ))}
              </div>
            )}

            {/* Main 3:4 Stage */}
            <div className="group relative flex-1 overflow-hidden rounded-2xl border border-line bg-surface-subtle">
              <div className="aspect-[3/4] w-full">
                {activeImage ? (
                  <img
                    src={activeImage}
                    alt={product.name}
                    onClick={() => setLightboxOpen(true)}
                    className="h-full w-full cursor-zoom-in object-cover transition duration-500 group-hover:scale-[1.03]"
                  />
                ) : (
                  <div className="flex h-full items-center justify-center text-ink-faint">
                    <ShoppingBag className="h-16 w-16 stroke-[1.1]" />
                  </div>
                )}
              </div>

              {hasDiscount && bestListing?.discountPercent && (
                <span className="absolute right-4 top-4 rounded-xl bg-brand px-3 py-1 text-xs font-black text-white shadow tabular-nums">
                  {formatNumberFa(bestListing.discountPercent)}٪ تخفیف
                </span>
              )}

              {activeImage && (
                <button
                  type="button"
                  onClick={() => setLightboxOpen(true)}
                  className="absolute bottom-4 left-4 flex h-10 w-10 items-center justify-center rounded-full bg-white/90 text-ink shadow backdrop-blur-sm transition hover:scale-105"
                  aria-label="بزرگ‌نمایی"
                >
                  <ZoomIn className="h-4 w-4" />
                </button>
              )}
            </div>
          </div>
        </div>

        {/* Left Column: Digistyle Purchase Panel */}
        <div className="lg:col-span-6">
          <div className="sticky top-32 space-y-6">
            <div>
              <div className="flex items-center justify-between gap-4">
                <span className="text-xs font-extrabold uppercase tracking-widest text-brand">
                  {product.brandName || product.categoryName || "کالکشن پوشاک"}
                </span>
                <div className="flex items-center gap-2">
                  <button
                    type="button"
                    onClick={() => toggleWishlist(product.productId)}
                    className={`flex h-9 w-9 items-center justify-center rounded-full border transition ${
                      liked ? "border-brand bg-brand-soft text-brand" : "border-line text-ink-muted hover:border-ink hover:text-ink"
                    }`}
                    aria-label="علاقه‌مندی"
                  >
                    <Heart className={`h-4 w-4 ${liked ? "fill-brand" : ""}`} />
                  </button>
                  <button
                    type="button"
                    onClick={handleShare}
                    className="flex h-9 w-9 items-center justify-center rounded-full border border-line text-ink-muted transition hover:border-ink hover:text-ink"
                    aria-label="اشتراک‌گذاری"
                  >
                    <Share2 className="h-4 w-4" />
                  </button>
                </div>
              </div>

              <h1 className="mt-2 text-2xl font-black leading-snug text-ink sm:text-3xl">{product.name}</h1>

              {product.shortDescription && (
                <p className="mt-3 text-sm leading-7 text-ink-muted">{product.shortDescription}</p>
              )}
            </div>

            {/* Pricing Strip */}
            <div className="rounded-2xl border border-line bg-surface-warm p-5">
              {bestListing ? (
                <div>
                  <div className="flex flex-wrap items-baseline justify-between gap-3 tabular-nums">
                    <div className="flex items-baseline gap-3">
                      <span className="text-2xl font-black text-ink sm:text-3xl">
                        {formatToman(bestListing.price)}
                      </span>
                      {hasDiscount && (
                        <span className="text-base text-ink-faint line-through">
                          {formatToman(bestListing.compareAtPrice)}
                        </span>
                      )}
                    </div>
                    {savingsRial > 0 && (
                      <span className="rounded-full bg-brand-soft px-3 py-1 text-xs font-extrabold text-brand">
                        سود شما: {formatToman(savingsRial)}
                      </span>
                    )}
                  </div>
                  <div className="mt-2 flex items-center gap-2 text-xs">
                    {bestListing.availableQuantity <= 3 && bestListing.availableQuantity > 0 ? (
                      <span className="font-bold text-brand">
                        تنها {formatNumberFa(bestListing.availableQuantity)} عدد در انبار باقی مانده!
                      </span>
                    ) : (
                      <span className="inline-flex items-center gap-1 font-semibold text-emerald-700">
                        <Check className="h-3.5 w-3.5" />
                        موجود در انبار ({formatNumberFa(bestListing.availableQuantity)} عدد) · آمادهٔ ارسال فوری
                      </span>
                    )}
                  </div>
                </div>
              ) : (
                <div className="text-sm font-bold text-ink-muted">این تنوع در حال حاضر ناموجود است.</div>
              )}
            </div>

            {/* Size / Variant Selector + Interactive Size Guide */}
            {variants.length > 0 && (
              <div>
                <div className="mb-3 flex items-center justify-between">
                  <span className="text-xs font-extrabold text-ink">
                    انتخاب سایز / تنوع:{" "}
                    <span className="text-brand">{selectedVariant?.name || selectedVariant?.sku}</span>
                  </span>
                  <button
                    type="button"
                    onClick={() => setSizeGuideOpen(true)}
                    className="inline-flex items-center gap-1.5 text-xs font-bold text-ink underline underline-offset-4 transition hover:text-brand"
                  >
                    <Ruler className="h-3.5 w-3.5" />
                    راهنمای سایزبندی (ایران / اروپا / ترکیه)
                  </button>
                </div>

                <div className="flex flex-wrap gap-2.5">
                  {variants.map((v) => {
                    const available = (v.listings?.[0]?.availableQuantity ?? 0) > 0;
                    const active = selectedVariantId === v.variantId;
                    return (
                      <button
                        key={v.variantId}
                        type="button"
                        onClick={() => {
                          setSelectedVariantId(v.variantId);
                          const variantImg = product.images?.find((i) => i.variantId === v.variantId);
                          if (variantImg) setActiveImage(variantImg.url);
                        }}
                        className={`min-w-14 rounded-xl border px-4 py-2.5 text-xs font-bold transition ${
                          active
                            ? "border-ink bg-ink text-white shadow-sm"
                            : available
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
            )}

            {/* CTA */}
            <div className="flex gap-3">
              <button
                type="button"
                onClick={handleAddToCart}
                disabled={adding || !bestListing || bestListing.availableQuantity <= 0}
                className="btn-primary flex-1 py-4 text-sm font-extrabold"
              >
                {adding ? <Loader2 className="h-5 w-5 animate-spin" /> : <ShoppingBag className="h-5 w-5" />}
                افزودن به سبد خرید
              </button>
            </div>

            {/* Trust Strip */}
            <div className="grid grid-cols-3 gap-2.5 border-t border-line pt-5 text-center text-[11px] font-semibold text-ink-muted">
              <div className="rounded-xl bg-surface-warm p-3">
                <ShieldCheck className="mx-auto mb-1.5 h-4 w-4 text-ink" />
                ضمانت اصالت کالا
              </div>
              <div className="rounded-xl bg-surface-warm p-3">
                <RotateCcw className="mx-auto mb-1.5 h-4 w-4 text-ink" />
                ۷ روز تعویض سایز
              </div>
              <div className="rounded-xl bg-surface-warm p-3">
                <Truck className="mx-auto mb-1.5 h-4 w-4 text-ink" />
                ارسال سریع سراسری
              </div>
            </div>
          </div>
        </div>
      </div>

      {/* Bottom Structured Tabs */}
      <div className="mt-16 border-t border-line pt-8">
        <div className="mb-6 flex gap-6 border-b border-line text-sm font-bold">
          {[
            { id: "desc", label: "توضیحات محصول" },
            { id: "specs", label: "مشخصات و ویژگی‌ها" },
            { id: "shipping", label: "ارسال و تعویض سایز" }
          ].map((t) => (
            <button
              key={t.id}
              type="button"
              onClick={() => setActiveTab(t.id as typeof activeTab)}
              className={`border-b-2 pb-3 transition ${
                activeTab === t.id ? "border-ink text-ink" : "border-transparent text-ink-muted hover:text-ink"
              }`}
            >
              {t.label}
            </button>
          ))}
        </div>

        {activeTab === "desc" && (
          <div className="max-w-3xl whitespace-pre-line text-sm leading-8 text-ink-muted">
            {product.fullDescription || product.description || product.shortDescription || "توضیح تکمیلی برای این محصول ثبت نشده است."}
          </div>
        )}

        {activeTab === "specs" && (
          <div className="max-w-2xl divide-y divide-line rounded-2xl border border-line bg-white">
            <SpecRow label="برند" value={product.brandName || "—"} />
            <SpecRow label="دسته‌بندی" value={product.categoryName || "—"} />
            {selectedVariant?.sku && <SpecRow label="کد کالا (SKU)" value={selectedVariant.sku} />}
            {selectedVariant?.weightGrams && <SpecRow label="وزن تقریبی" value={`${formatNumberFa(selectedVariant.weightGrams)} گرم`} />}
            {selectedVariant?.attributes?.map((a) => (
              <SpecRow key={a.attributeId} label={a.name} value={a.value} />
            ))}
          </div>
        )}

        {activeTab === "shipping" && (
          <div className="max-w-2xl space-y-3 text-sm leading-7 text-ink-muted">
            <p>• سفارش‌های موجود در انبار ایران طی ۱ تا ۳ روز کاری با پست پیشتاز یا تیپاکس به سراسر کشور ارسال می‌شوند.</p>
            <p>• در صورت عدم تطابق سایز، تا ۷ روز پس از تحویل (در شرایط آکبند با اتیکت اصلی) امکان تعویض سایز یا مرجوعی وجود دارد.</p>
          </div>
        )}
      </div>

      {/* Size Guide Modal (Digistyle / Turkey Apparel & Footwear Standard) */}
      {sizeGuideOpen && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/55 p-4 backdrop-blur-[2px]">
          <div className="max-h-[88vh] w-full max-w-2xl overflow-y-auto rounded-2xl bg-white p-6 shadow-2xl">
            <div className="mb-4 flex items-center justify-between border-b border-line pb-3">
              <h3 className="flex items-center gap-2 text-base font-black text-ink">
                <Ruler className="h-5 w-5 text-brand" />
                راهنمای سایزبندی پوشاک و کفش (EU / TR / CM)
              </h3>
              <button type="button" onClick={() => setSizeGuideOpen(false)} className="rounded-lg p-1 hover:bg-surface-subtle">
                <X className="h-5 w-5" />
              </button>
            </div>

            <div className="space-y-6 text-xs">
              <div>
                <div className="mb-2 font-extrabold text-ink">جدول سایز پوشاک (بالاتنه و پالتو)</div>
                <table className="w-full overflow-hidden rounded-xl border border-line text-center tabular-nums">
                  <thead className="bg-surface-warm font-bold text-ink">
                    <tr>
                      <th className="py-2">سایز بین‌المللی</th>
                      <th className="py-2">سایز اروپا / ترکیه</th>
                      <th className="py-2">دور سینه (cm)</th>
                      <th className="py-2">دور کمر (cm)</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-line">
                    {[
                      ["S", "36 - 38", "86 - 92", "70 - 76"],
                      ["M", "38 - 40", "92 - 98", "76 - 82"],
                      ["L", "40 - 42", "98 - 104", "82 - 88"],
                      ["XL", "42 - 44", "104 - 110", "88 - 94"]
                    ].map((r) => (
                      <tr key={r[0]}>
                        <td className="py-2 font-bold">{r[0]}</td>
                        <td className="py-2">{r[1]}</td>
                        <td className="py-2">{r[2]}</td>
                        <td className="py-2">{r[3]}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>

              <div>
                <div className="mb-2 font-extrabold text-ink">جدول سایز کفش و کتانی</div>
                <table className="w-full overflow-hidden rounded-xl border border-line text-center tabular-nums">
                  <thead className="bg-surface-warm font-bold text-ink">
                    <tr>
                      <th className="py-2">سایز EU / ایران</th>
                      <th className="py-2">طول کف پا (cm)</th>
                      <th className="py-2">سایز US</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-line">
                    {[
                      ["38", "24.0", "7"],
                      ["39", "24.7", "7.5"],
                      ["40", "25.3", "8"],
                      ["41", "26.0", "8.5"],
                      ["42", "26.7", "9"],
                      ["43", "27.3", "10"],
                      ["44", "28.0", "10.5"]
                    ].map((r) => (
                      <tr key={r[0]}>
                        <td className="py-2 font-bold">{r[0]}</td>
                        <td className="py-2">{r[1]}</td>
                        <td className="py-2">{r[2]}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
          </div>
        </div>
      )}

      {/* Lightbox Modal */}
      {lightboxOpen && activeImage && (
        <div
          onClick={() => setLightboxOpen(false)}
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/85 p-4 backdrop-blur-sm"
        >
          <button
            type="button"
            onClick={() => setLightboxOpen(false)}
            className="absolute left-5 top-5 flex h-10 w-10 items-center justify-center rounded-full bg-white/15 text-white hover:bg-white/25"
          >
            <X className="h-5 w-5" />
          </button>
          <img
            src={activeImage}
            alt={product.name}
            onClick={(e) => e.stopPropagation()}
            className="max-h-[90vh] max-w-full rounded-xl object-contain shadow-2xl"
          />
        </div>
      )}
    </div>
  );
}

function SpecRow({ label, value }: { label: string; value: string }) {
  return (
    <div className="grid grid-cols-3 gap-4 px-5 py-3 text-xs">
      <span className="font-semibold text-ink-muted">{label}</span>
      <span className="col-span-2 font-bold text-ink">{value}</span>
    </div>
  );
}
