"use client";

import { useState } from "react";
import { CreditCard, Save, Sparkles } from "lucide-react";
import type { StoreSettings } from "@/lib/api-types";
import { ApiError, apiRequest } from "@/lib/client-api";
import { rialToToman, tomanToRial } from "@/lib/money";
import { useApp } from "@/components/AppProvider";

export default function AdminSettingsPage() {
  const { settings } = useApp();
  const [saving, setSaving] = useState(false);
  const [presetBusy, setPresetBusy] = useState(false);
  const [msg, setMsg] = useState<{ type: "ok" | "err"; text: string } | null>(null);

  const [form, setForm] = useState({
    storeMode: settings.storeMode,
    storeName: settings.storeName,
    tagline: settings.tagline || "",
    logoUrl: settings.logoUrl || "",
    faviconUrl: settings.faviconUrl || "",
    primaryColor: settings.primaryColor || "#8F2D3A",
    secondaryColor: settings.secondaryColor || "#18181B",
    supportPhone: settings.supportPhone || "",
    supportEmail: settings.supportEmail || "",
    address: settings.address || "",
    seoTitle: settings.seoTitle || "",
    seoDescription: settings.seoDescription || "",
    freeShippingThresholdToman:
      settings.freeShippingThresholdRial != null ? String(rialToToman(settings.freeShippingThresholdRial)) : "",
    currencyLabel: settings.currencyLabel || "تومان",
    enableCod: settings.enableCod,
    enableBankTransfer: settings.enableBankTransfer,
    bankTransferInstructions: settings.bankTransferInstructions || "",
    enableProxyOrders: settings.enableProxyOrders
  });

  const handleSave = async (e: React.FormEvent) => {
    e.preventDefault();
    setSaving(true);
    setMsg(null);
    try {
      await apiRequest<StoreSettings>("/api/v1/admin/store/settings", {
        method: "PUT",
        body: JSON.stringify({
          storeMode: form.storeMode,
          storeName: form.storeName.trim(),
          tagline: form.tagline.trim() || null,
          logoUrl: form.logoUrl.trim() || null,
          faviconUrl: form.faviconUrl.trim() || null,
          primaryColor: form.primaryColor.trim() || null,
          secondaryColor: form.secondaryColor.trim() || null,
          supportPhone: form.supportPhone.trim() || null,
          supportEmail: form.supportEmail.trim() || null,
          address: form.address.trim() || null,
          enamadHtml: settings.enamadHtml || null,
          socialLinksJson: settings.socialLinksJson || null,
          seoTitle: form.seoTitle.trim() || null,
          seoDescription: form.seoDescription.trim() || null,
          freeShippingThresholdRial: form.freeShippingThresholdToman
            ? tomanToRial(Number(form.freeShippingThresholdToman))
            : null,
          currencyLabel: form.currencyLabel.trim() || "تومان",
          enableCod: form.enableCod,
          enableBankTransfer: form.enableBankTransfer,
          bankTransferInstructions: form.bankTransferInstructions.trim() || null,
          enableProxyOrders: form.enableProxyOrders
        })
      });
      setMsg({ type: "ok", text: "تنظیمات ذخیره شد. برای اعمال رنگ و هدر در حال تازه‌سازی..." });
      setTimeout(() => window.location.reload(), 600);
    } catch (e) {
      setMsg({ type: "err", text: e instanceof ApiError ? e.message : "ذخیرهٔ تنظیمات ناموفق بود." });
    } finally {
      setSaving(false);
    }
  };

  const applyClothingPreset = async () => {
    if (!window.confirm("دسته‌بندی‌ها و ویژگی‌های استاندارد فروشگاه پوشاک و کفش ایجاد شود؟")) return;
    setPresetBusy(true);
    setMsg(null);
    try {
      await apiRequest("/api/v1/admin/catalog/apply-preset/clothing", { method: "POST" });
      setMsg({ type: "ok", text: "پریست پوشاک و کفش با موفقیت اعمال شد." });
    } catch (e) {
      setMsg({ type: "err", text: e instanceof ApiError ? e.message : "اعمال پریست ناموفق بود." });
    } finally {
      setPresetBusy(false);
    }
  };

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 className="text-2xl font-extrabold text-ink">تنظیمات فروشگاه و کارت‌به‌کارت</h1>
          <p className="mt-1 text-sm text-ink-muted">
            اطلاعات برند، شماره کارت برای واریز خریدهای ترکیه و فعال‌سازی ماژول خرید با لینک.
          </p>
        </div>
        <button type="button" onClick={applyClothingPreset} disabled={presetBusy} className="btn-dark py-2.5 text-xs">
          <Sparkles className="h-4 w-4" />
          {presetBusy ? "در حال اعمال..." : "راه‌اندازی سریع پوشاک و کفش"}
        </button>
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

      <form onSubmit={handleSave} className="space-y-6">
        {/* Modules & Card-to-Card */}
        <div className="card space-y-4 p-6">
          <h2 className="flex items-center gap-2 text-base font-extrabold text-ink">
            <CreditCard className="h-5 w-5 text-brand" />
            ماژول خرید از ترکیه و روش‌های پرداخت
          </h2>
          <div className="flex flex-wrap gap-6 text-sm font-semibold">
            <label className="flex items-center gap-2">
              <input type="checkbox" checked={form.enableProxyOrders} onChange={(e) => setForm({ ...form, enableProxyOrders: e.target.checked })} className="h-4 w-4 accent-brand" />
              فعال‌سازی خرید با لینک از ترکیه / خارج
            </label>
            <label className="flex items-center gap-2">
              <input type="checkbox" checked={form.enableBankTransfer} onChange={(e) => setForm({ ...form, enableBankTransfer: e.target.checked })} className="h-4 w-4 accent-brand" />
              پرداخت کارت‌به‌کارت
            </label>
            <label className="flex items-center gap-2">
              <input type="checkbox" checked={form.enableCod} onChange={(e) => setForm({ ...form, enableCod: e.target.checked })} className="h-4 w-4 accent-brand" />
              پرداخت در محل (COD)
            </label>
          </div>

          <div>
            <label className="mb-1 block text-xs font-bold text-ink">
              شماره کارت، شماره شبا و نام صاحب حساب (بلافاصله پس از ثبت سفارش به مشتری نمایش داده می‌شود)
            </label>
            <textarea
              rows={4}
              value={form.bankTransferInstructions}
              onChange={(e) => setForm({ ...form, bankTransferInstructions: e.target.value })}
              className="input-field leading-7"
              placeholder={"بانک سامان / بلو\nشماره کارت: 6219-8610-XXXX-XXXX\nشبا: IR000560611800000000000000\nبه نام: ..."}
            />
          </div>

          <div className="grid gap-4 sm:grid-cols-2">
            <div>
              <label className="mb-1 block text-xs font-semibold">حالت فروشگاه</label>
              <select
                value={form.storeMode}
                onChange={(e) => setForm({ ...form, storeMode: e.target.value as "SingleVendor" | "Marketplace" })}
                className="input-field"
              >
                <option value="SingleVendor">تک‌فروشنده (فروشگاه اختصاصی)</option>
                <option value="Marketplace">چندفروشنده (مارکت‌پلیس)</option>
              </select>
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">آستانهٔ ارسال رایگان (تومان — خالی = غیرفعال)</label>
              <input
                type="number"
                value={form.freeShippingThresholdToman}
                onChange={(e) => setForm({ ...form, freeShippingThresholdToman: e.target.value })}
                className="input-field tabular-nums"
                dir="ltr"
              />
            </div>
          </div>
        </div>

        {/* Branding */}
        <div className="card space-y-4 p-6">
          <h2 className="text-base font-extrabold text-ink">هویت بصری و برندینگ</h2>
          <div className="grid gap-4 sm:grid-cols-2">
            <div>
              <label className="mb-1 block text-xs font-semibold">نام فروشگاه</label>
              <input value={form.storeName} onChange={(e) => setForm({ ...form, storeName: e.target.value })} required className="input-field" />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">شعار کوتاه</label>
              <input value={form.tagline} onChange={(e) => setForm({ ...form, tagline: e.target.value })} className="input-field" />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">آدرس لوگو (URL)</label>
              <input value={form.logoUrl} onChange={(e) => setForm({ ...form, logoUrl: e.target.value })} className="input-field" dir="ltr" />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">آدرس فاوآیکون (URL)</label>
              <input value={form.faviconUrl} onChange={(e) => setForm({ ...form, faviconUrl: e.target.value })} className="input-field" dir="ltr" />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">رنگ اصلی برند</label>
              <div className="flex gap-2">
                <input type="color" value={form.primaryColor} onChange={(e) => setForm({ ...form, primaryColor: e.target.value })} className="h-10 w-12 cursor-pointer rounded-lg border border-line" />
                <input value={form.primaryColor} onChange={(e) => setForm({ ...form, primaryColor: e.target.value })} className="input-field" dir="ltr" />
              </div>
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">رنگ دوم / تیره</label>
              <div className="flex gap-2">
                <input type="color" value={form.secondaryColor} onChange={(e) => setForm({ ...form, secondaryColor: e.target.value })} className="h-10 w-12 cursor-pointer rounded-lg border border-line" />
                <input value={form.secondaryColor} onChange={(e) => setForm({ ...form, secondaryColor: e.target.value })} className="input-field" dir="ltr" />
              </div>
            </div>
          </div>
        </div>

        {/* Contact & SEO */}
        <div className="card space-y-4 p-6">
          <h2 className="text-base font-extrabold text-ink">اطلاعات تماس و سئو</h2>
          <div className="grid gap-4 sm:grid-cols-2">
            <div>
              <label className="mb-1 block text-xs font-semibold">شماره پشتیبانی</label>
              <input value={form.supportPhone} onChange={(e) => setForm({ ...form, supportPhone: e.target.value })} className="input-field" dir="ltr" />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">ایمیل پشتیبانی</label>
              <input value={form.supportEmail} onChange={(e) => setForm({ ...form, supportEmail: e.target.value })} className="input-field" dir="ltr" />
            </div>
          </div>
          <div>
            <label className="mb-1 block text-xs font-semibold">نشانی</label>
            <input value={form.address} onChange={(e) => setForm({ ...form, address: e.target.value })} className="input-field" />
          </div>
          <div className="grid gap-4 sm:grid-cols-2">
            <div>
              <label className="mb-1 block text-xs font-semibold">عنوان سئو (Meta Title)</label>
              <input value={form.seoTitle} onChange={(e) => setForm({ ...form, seoTitle: e.target.value })} className="input-field" />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold">توضیحات سئو (Meta Description)</label>
              <input value={form.seoDescription} onChange={(e) => setForm({ ...form, seoDescription: e.target.value })} className="input-field" />
            </div>
          </div>
        </div>

        <button type="submit" disabled={saving} className="btn-primary px-8">
          <Save className="h-4 w-4" />
          {saving ? "در حال ذخیره..." : "ذخیرهٔ تمام تنظیمات"}
        </button>
      </form>
    </div>
  );
}
