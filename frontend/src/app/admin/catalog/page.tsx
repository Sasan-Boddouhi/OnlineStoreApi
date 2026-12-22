"use client";

import { useCallback, useEffect, useState } from "react";
import { Plus, RefreshCw, Sparkles, Tag } from "lucide-react";
import type { CategoryTreeNode, PagedResult, ProductSummary } from "@/lib/api-types";
import { ApiError, apiRequest } from "@/lib/client-api";
import { formatNumberFa, formatToman, rialToToman, tomanToRial } from "@/lib/money";

interface FlatCategory {
  id: number;
  name: string;
}

function flattenCategories(nodes: CategoryTreeNode[], prefix = ""): FlatCategory[] {
  const out: FlatCategory[] = [];
  for (const n of nodes) {
    out.push({ id: n.categoryId, name: prefix ? `${prefix} / ${n.categoryName}` : n.categoryName });
    if (n.children?.length) out.push(...flattenCategories(n.children, prefix ? `${prefix} / ${n.categoryName}` : n.categoryName));
  }
  return out;
}

export default function AdminCatalogPage() {
  const [products, setProducts] = useState<PagedResult<ProductSummary> | null>(null);
  const [categories, setCategories] = useState<FlatCategory[]>([]);
  const [loading, setLoading] = useState(true);
  const [msg, setMsg] = useState<{ type: "ok" | "err"; text: string } | null>(null);

  // Create Category
  const [catName, setCatName] = useState("");
  const [catBusy, setCatBusy] = useState(false);

  // Create Product
  const [prodName, setProdName] = useState("");
  const [prodCatId, setProdCatId] = useState("");
  const [prodPriceToman, setProdPriceToman] = useState("");
  const [prodStock, setProdStock] = useState("10");
  const [prodDesc, setProdDesc] = useState("");
  const [prodImage, setProdImage] = useState("");
  const [prodBusy, setProdBusy] = useState(false);

  // Quick Offer Modal
  const [offerTarget, setOfferTarget] = useState<{ productId: number; variantId: number; name: string; priceToman: string; compareToman: string; addedQty: string } | null>(null);
  const [offerBusy, setOfferBusy] = useState(false);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const [tree, prods] = await Promise.all([
        apiRequest<CategoryTreeNode[]>("/api/v1/categories/tree"),
        apiRequest<PagedResult<ProductSummary>>("/api/v1/products?pageSize=40")
      ]);
      const flat = flattenCategories(tree);
      setCategories(flat);
      if (!prodCatId && flat[0]) setProdCatId(String(flat[0].id));
      setProducts(prods);
    } catch (e) {
      setMsg({ type: "err", text: e instanceof ApiError ? e.message : "خطا در دریافت کاتالوگ" });
    } finally {
      setLoading(false);
    }
  }, [prodCatId]);

  useEffect(() => {
    void load();
  }, [load]);

  const handleApplyPreset = async () => {
    if (!window.confirm("پریست پوشاک و کفش اعمال شود؟")) return;
    setMsg(null);
    try {
      await apiRequest("/api/v1/admin/catalog/apply-preset/clothing", { method: "POST" });
      setMsg({ type: "ok", text: "پریست پوشاک و کفش اعمال شد." });
      await load();
    } catch (e) {
      setMsg({ type: "err", text: e instanceof ApiError ? e.message : "اعمال پریست ناموفق بود." });
    }
  };

  const handleCreateCategory = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!catName.trim()) return;
    setCatBusy(true);
    setMsg(null);
    try {
      await apiRequest("/api/v1/categories", {
        method: "POST",
        body: JSON.stringify({ name: catName.trim() })
      });
      setCatName("");
      setMsg({ type: "ok", text: "دسته‌بندی جدید ایجاد شد." });
      await load();
    } catch (e) {
      setMsg({ type: "err", text: e instanceof ApiError ? e.message : "ایجاد دسته‌بندی ناموفق بود." });
    } finally {
      setCatBusy(false);
    }
  };

  const handleCreateProduct = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!prodName.trim() || !prodCatId) return;
    setProdBusy(true);
    setMsg(null);
    try {
      const created = await apiRequest<ProductSummary>("/api/v1/products", {
        method: "POST",
        body: JSON.stringify({
          name: prodName.trim(),
          unit: "Piece",
          categoryId: Number(prodCatId),
          shortDescription: prodDesc.trim() || null,
          description: prodDesc.trim() || null
        })
      });

      if (prodImage.trim()) {
        await apiRequest(`/api/v1/products/${created.productId}/images/url`, {
          method: "POST",
          body: JSON.stringify({ imageUrl: prodImage.trim(), isPrimary: true })
        }).catch(() => {});
      }

      const defaultVariantId = created.variants?.[0]?.variantId;
      if (defaultVariantId && prodPriceToman) {
        await apiRequest(`/api/v1/products/${created.productId}/variants/${defaultVariantId}/offer`, {
          method: "PUT",
          body: JSON.stringify({
            price: tomanToRial(Number(prodPriceToman)),
            status: "Active",
            addedQuantity: Number(prodStock || 0)
          })
        });
      }

      setProdName("");
      setProdPriceToman("");
      setProdStock("10");
      setProdDesc("");
      setProdImage("");
      setMsg({ type: "ok", text: "محصول با موفقیت ایجاد شد." });
      await load();
    } catch (e) {
      setMsg({ type: "err", text: e instanceof ApiError ? e.message : "ایجاد محصول ناموفق بود." });
    } finally {
      setProdBusy(false);
    }
  };

  const handleSaveOffer = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!offerTarget) return;
    setOfferBusy(true);
    setMsg(null);
    try {
      await apiRequest(`/api/v1/products/${offerTarget.productId}/variants/${offerTarget.variantId}/offer`, {
        method: "PUT",
        body: JSON.stringify({
          price: tomanToRial(Number(offerTarget.priceToman)),
          compareAtPrice: offerTarget.compareToman ? tomanToRial(Number(offerTarget.compareToman)) : null,
          status: "Active",
          addedQuantity: Number(offerTarget.addedQty || 0)
        })
      });
      setOfferTarget(null);
      setMsg({ type: "ok", text: "قیمت و موجودی کالا به‌روزرسانی شد." });
      await load();
    } catch (e) {
      setMsg({ type: "err", text: e instanceof ApiError ? e.message : "ثبت قیمت ناموفق بود." });
    } finally {
      setOfferBusy(false);
    }
  };

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 className="text-2xl font-extrabold text-ink">مدیریت کاتالوگ و موجودی</h1>
          <p className="mt-1 text-sm text-ink-muted">
            ثبت سریع کالاهای موجود فروشگاه با قیمت به <strong className="text-ink">تومان</strong> و اعمال پریست پوشاک و کفش.
          </p>
        </div>
        <div className="flex gap-2">
          <button type="button" onClick={load} className="btn-secondary py-2 text-xs">
            <RefreshCw className={`h-4 w-4 ${loading ? "animate-spin" : ""}`} />
            تازه‌سازی
          </button>
          <button type="button" onClick={handleApplyPreset} className="btn-dark py-2 text-xs">
            <Sparkles className="h-4 w-4" />
            پریست پوشاک
          </button>
        </div>
      </div>

      {msg && (
        <div
          className={`rounded-xl border px-4 py-3 text-sm ${
            msg.type === "ok"
              ? "border-emerald-200 bg-emerald-50 text-emerald-800"
              : "border-red-200 bg-red-50 text-red-700"
          }`}
        >
          {msg.text}
        </div>
      )}

      <div className="grid gap-6 lg:grid-cols-[1fr_320px]">
        {/* Quick Create Product */}
        <form onSubmit={handleCreateProduct} className="card space-y-4 p-5">
          <h2 className="flex items-center gap-2 text-base font-extrabold text-ink">
            <Plus className="h-5 w-5 text-brand" />
            افزودن سریع محصول موجود
          </h2>
          <div className="grid gap-3 sm:grid-cols-2">
            <div>
              <label className="mb-1 block text-xs font-semibold">نام محصول</label>
              <input value={prodName} onChange={(e) => setProdName(e.target.value)} required className="input-field" placeholder="مثال: کتانی رانینگ مشکی نایکی" />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">دسته‌بندی</label>
              <select value={prodCatId} onChange={(e) => setProdCatId(e.target.value)} required className="input-field">
                <option value="">انتخاب کنید...</option>
                {categories.map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name}
                  </option>
                ))}
              </select>
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">قیمت فروش (تومان)</label>
              <input type="number" value={prodPriceToman} onChange={(e) => setProdPriceToman(e.target.value)} className="input-field tabular-nums" dir="ltr" placeholder="2500000" />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">موجودی اولیه</label>
              <input type="number" min="0" value={prodStock} onChange={(e) => setProdStock(e.target.value)} className="input-field tabular-nums" dir="ltr" />
            </div>
          </div>
          <div>
            <label className="mb-1 block text-xs font-semibold">آدرس تصویر اصلی (اختیاری)</label>
            <input value={prodImage} onChange={(e) => setProdImage(e.target.value)} className="input-field" dir="ltr" placeholder="https://..." />
          </div>
          <div>
            <label className="mb-1 block text-xs font-semibold">توضیح کوتاه</label>
            <textarea rows={2} value={prodDesc} onChange={(e) => setProdDesc(e.target.value)} className="input-field" />
          </div>
          <button type="submit" disabled={prodBusy || categories.length === 0} className="btn-primary">
            <Plus className="h-4 w-4" />
            {prodBusy ? "در حال ثبت..." : "ثبت محصول"}
          </button>
        </form>

        {/* Quick Create Category */}
        <form onSubmit={handleCreateCategory} className="card space-y-4 self-start p-5">
          <h2 className="flex items-center gap-2 text-base font-extrabold text-ink">
            <Tag className="h-5 w-5 text-brand" />
            دسته‌بندی جدید
          </h2>
          <div>
            <label className="mb-1 block text-xs font-semibold">نام دسته</label>
            <input value={catName} onChange={(e) => setCatName(e.target.value)} required className="input-field" placeholder="مثال: کاپشن مردانه" />
          </div>
          <button type="submit" disabled={catBusy} className="btn-dark w-full">
            {catBusy ? "در حال ایجاد..." : "افزودن دسته"}
          </button>
          <div className="border-t border-line pt-3 text-xs text-ink-muted">
            تعداد دسته‌ها: <strong className="text-ink">{formatNumberFa(categories.length)}</strong>
          </div>
        </form>
      </div>

      {/* Product List */}
      <div className="card overflow-hidden">
        <div className="border-b border-line px-5 py-3 text-sm font-extrabold text-ink">
          فهرست محصولات ({formatNumberFa(products?.totalCount ?? 0)})
        </div>
        {loading && !products ? (
          <div className="p-8 text-center text-sm text-ink-muted">در حال بارگذاری...</div>
        ) : !products || products.items.length === 0 ? (
          <div className="p-8 text-center text-sm text-ink-muted">هنوز محصولی ثبت نشده است.</div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[650px] text-right text-sm">
              <thead className="border-b border-line bg-surface-subtle text-xs text-ink-muted">
                <tr>
                  <th className="px-4 py-3">محصول</th>
                  <th className="px-4 py-3">دسته</th>
                  <th className="px-4 py-3">حداقل قیمت</th>
                  <th className="px-4 py-3">موجودی</th>
                  <th className="px-4 py-3">عملیات</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-line">
                {products.items.map((p) => {
                  const v = p.variants?.[0];
                  const listing = v?.listings?.[0];
                  return (
                    <tr key={p.productId}>
                      <td className="px-4 py-3 font-semibold text-ink">{p.name}</td>
                      <td className="px-4 py-3 text-xs text-ink-muted">{p.categoryName || "—"}</td>
                      <td className="px-4 py-3 tabular-nums">
                        {p.minPrice != null ? formatToman(p.minPrice) : "قیمت‌گذاری نشده"}
                      </td>
                      <td className="px-4 py-3">
                        <span className={`badge ${p.inStock ? "bg-emerald-50 text-emerald-700" : "bg-stone-100 text-stone-600"}`}>
                          {p.inStock ? "موجود" : "ناموجود"}
                        </span>
                      </td>
                      <td className="px-4 py-3">
                        {v ? (
                          <button
                            type="button"
                            onClick={() =>
                              setOfferTarget({
                                productId: p.productId,
                                variantId: v.variantId,
                                name: p.name,
                                priceToman: listing ? String(rialToToman(listing.price)) : "",
                                compareToman: listing?.compareAtPrice ? String(rialToToman(listing.compareAtPrice)) : "",
                                addedQty: "0"
                              })
                            }
                            className="btn-secondary px-3 py-1.5 text-xs"
                          >
                            ویرایش قیمت / شارژ
                          </button>
                        ) : (
                          <span className="text-xs text-ink-faint">بدون واریانت</span>
                        )}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {/* Offer Edit Modal */}
      {offerTarget && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 p-4">
          <form onSubmit={handleSaveOffer} className="w-full max-w-md space-y-4 rounded-2xl bg-white p-6 shadow-2xl">
            <h3 className="text-base font-extrabold text-ink">قیمت و موجودی: {offerTarget.name}</h3>
            <div>
              <label className="mb-1 block text-xs font-semibold">قیمت فروش (تومان)</label>
              <input type="number" required value={offerTarget.priceToman} onChange={(e) => setOfferTarget({ ...offerTarget, priceToman: e.target.value })} className="input-field tabular-nums" dir="ltr" />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">قیمت قبل از تخفیف (تومان، اختیاری)</label>
              <input type="number" value={offerTarget.compareToman} onChange={(e) => setOfferTarget({ ...offerTarget, compareToman: e.target.value })} className="input-field tabular-nums" dir="ltr" />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">افزایش موجودی (عدد)</label>
              <input type="number" min="0" value={offerTarget.addedQty} onChange={(e) => setOfferTarget({ ...offerTarget, addedQty: e.target.value })} className="input-field tabular-nums" dir="ltr" />
            </div>
            <div className="flex justify-end gap-2">
              <button type="button" onClick={() => setOfferTarget(null)} className="btn-secondary">انصراف</button>
              <button type="submit" disabled={offerBusy} className="btn-primary">
                {offerBusy ? "در حال ثبت..." : "ذخیره"}
              </button>
            </div>
          </form>
        </div>
      )}
    </div>
  );
}
