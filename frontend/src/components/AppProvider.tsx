"use client";

import React, { createContext, useCallback, useContext, useEffect, useState } from "react";
import { CheckCircle2, AlertCircle } from "lucide-react";
import type { CartDto, CategoryTreeNode, CurrentUser, ProductSummary, StoreSettings } from "@/lib/api-types";
import { apiRequest } from "@/lib/client-api";
import { CartDrawer } from "./CartDrawer";
import { QuickViewModal } from "./QuickViewModal";

interface ToastItem {
  id: number;
  text: string;
  type: "ok" | "err";
}

interface AppContextValue {
  settings: StoreSettings;
  categories: CategoryTreeNode[];
  user: CurrentUser | null;
  isAdmin: boolean;
  authLoading: boolean;
  cart: CartDto | null;
  cartDrawerOpen: boolean;
  openCartDrawer: () => void;
  closeCartDrawer: () => void;
  quickViewProduct: ProductSummary | null;
  openQuickView: (product: ProductSummary) => void;
  closeQuickView: () => void;
  wishlistIds: Set<number>;
  toggleWishlist: (productId: number) => Promise<void>;
  showToast: (text: string, type?: "ok" | "err") => void;
  refreshUser: () => Promise<void>;
  refreshCart: () => Promise<void>;
  logout: () => Promise<void>;
  setUserDirect: (user: CurrentUser | null) => void;
}

const AppContext = createContext<AppContextValue | null>(null);
const WISHLIST_LS_KEY = "store_wishlist_ids_v1";

export function AppProvider({
  initialSettings,
  initialCategories = [],
  children
}: {
  initialSettings: StoreSettings;
  initialCategories?: CategoryTreeNode[];
  children: React.ReactNode;
}) {
  const [user, setUser] = useState<CurrentUser | null>(null);
  const [authLoading, setAuthLoading] = useState(true);
  const [cart, setCart] = useState<CartDto | null>(null);
  const [cartDrawerOpen, setCartDrawerOpen] = useState(false);
  const [quickViewProduct, setQuickViewProduct] = useState<ProductSummary | null>(null);
  const [wishlistIds, setWishlistIds] = useState<Set<number>>(new Set());
  const [toasts, setToasts] = useState<ToastItem[]>([]);

  const showToast = useCallback((text: string, type: "ok" | "err" = "ok") => {
    const id = Date.now() + Math.random();
    setToasts((prev) => [...prev.slice(-2), { id, text, type }]);
    setTimeout(() => {
      setToasts((prev) => prev.filter((t) => t.id !== id));
    }, 3200);
  }, []);

  const refreshUser = useCallback(async () => {
    try {
      const res = await fetch("/api/auth/session", { cache: "no-store" });
      if (res.ok) {
        const data = await res.json();
        setUser(data.user || null);
      } else {
        setUser(null);
      }
    } catch {
      setUser(null);
    } finally {
      setAuthLoading(false);
    }
  }, []);

  const refreshCart = useCallback(async () => {
    try {
      const data = await apiRequest<CartDto>("/api/v1/carts/current");
      setCart(data);
    } catch {
      // ignore when backend offline
    }
  }, []);

  // Load wishlist from localStorage (guest) or backend (authenticated)
  useEffect(() => {
    if (user) {
      apiRequest<{ productId: number }[]>("/api/v1/wishlist")
        .then((items) => {
          if (Array.isArray(items)) setWishlistIds(new Set(items.map((x) => x.productId)));
        })
        .catch(() => {});
    } else {
      try {
        const raw = localStorage.getItem(WISHLIST_LS_KEY);
        if (raw) {
          const parsed = JSON.parse(raw);
          if (Array.isArray(parsed)) setWishlistIds(new Set(parsed.filter((n) => typeof n === "number")));
        }
      } catch {
        // ignore storage errors
      }
    }
  }, [user]);

  const toggleWishlist = useCallback(
    async (productId: number) => {
      const exists = wishlistIds.has(productId);
      const next = new Set(wishlistIds);
      if (exists) next.delete(productId);
      else next.add(productId);
      setWishlistIds(next);

      if (user) {
        try {
          if (exists) {
            await apiRequest(`/api/v1/wishlist/${productId}`, { method: "DELETE" });
            showToast("از علاقه‌مندی‌ها حذف شد.");
          } else {
            await apiRequest(`/api/v1/wishlist/${productId}`, { method: "POST" });
            showToast("به لیست علاقه‌مندی‌ها اضافه شد.");
          }
        } catch {
          setWishlistIds(wishlistIds);
          showToast("تغییر لیست علاقه‌مندی انجام نشد.", "err");
        }
      } else {
        try {
          localStorage.setItem(WISHLIST_LS_KEY, JSON.stringify(Array.from(next)));
        } catch {
          // ignore
        }
        showToast(exists ? "از علاقه‌مندی‌ها حذف شد." : "به علاقه‌مندی‌ها اضافه شد.");
      }
    },
    [wishlistIds, user, showToast]
  );

  const logout = useCallback(async () => {
    await fetch("/api/auth/session", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ action: "logout" })
    });
    setUser(null);
    setWishlistIds(new Set());
    await refreshCart();
    showToast("از حساب کاربری خارج شدید.");
  }, [refreshCart, showToast]);

  useEffect(() => {
    void refreshUser();
    void refreshCart();
  }, [refreshUser, refreshCart]);

  const isAdmin = Boolean(
    user?.permissions?.includes("admin.full") ||
      user?.roles?.some((r) => r === "Admin" || r === "SuperAdmin")
  );

  return (
    <AppContext.Provider
      value={{
        settings: initialSettings,
        categories: initialCategories,
        user,
        isAdmin,
        authLoading,
        cart,
        cartDrawerOpen,
        openCartDrawer: () => setCartDrawerOpen(true),
        closeCartDrawer: () => setCartDrawerOpen(false),
        quickViewProduct,
        openQuickView: (p) => setQuickViewProduct(p),
        closeQuickView: () => setQuickViewProduct(null),
        wishlistIds,
        toggleWishlist,
        showToast,
        refreshUser,
        refreshCart,
        logout,
        setUserDirect: setUser
      }}
    >
      {children}

      {/* Global Slide-over Bag Drawer & Quick View Modal */}
      <CartDrawer />
      <QuickViewModal />

      {/* Crisp Editorial Toasts */}
      {toasts.length > 0 && (
        <div className="pointer-events-none fixed bottom-5 right-5 z-[70] flex flex-col gap-2">
          {toasts.map((t) => (
            <div
              key={t.id}
              className={`animate-slide-up pointer-events-auto flex items-center gap-2 rounded-xl px-4 py-3 text-xs font-semibold shadow-editorial-lg ${
                t.type === "ok"
                  ? "bg-brand-dark text-white"
                  : "border border-red-200 bg-red-50 text-red-800"
              }`}
            >
              {t.type === "ok" ? (
                <CheckCircle2 className="h-4 w-4 text-emerald-400" />
              ) : (
                <AlertCircle className="h-4 w-4 text-red-600" />
              )}
              <span>{t.text}</span>
            </div>
          ))}
        </div>
      )}
    </AppContext.Provider>
  );
}

export function useApp() {
  const ctx = useContext(AppContext);
  if (!ctx) throw new Error("useApp must be used within AppProvider");
  return ctx;
}
