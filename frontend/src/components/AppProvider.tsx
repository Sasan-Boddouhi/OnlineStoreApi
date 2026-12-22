"use client";

import React, { createContext, useCallback, useContext, useEffect, useState } from "react";
import type { CartDto, CurrentUser, StoreSettings } from "@/lib/api-types";
import { apiRequest } from "@/lib/client-api";

interface AppContextValue {
  settings: StoreSettings;
  user: CurrentUser | null;
  isAdmin: boolean;
  authLoading: boolean;
  cart: CartDto | null;
  refreshUser: () => Promise<void>;
  refreshCart: () => Promise<void>;
  logout: () => Promise<void>;
  setUserDirect: (user: CurrentUser | null) => void;
}

const AppContext = createContext<AppContextValue | null>(null);

export function AppProvider({
  initialSettings,
  children
}: {
  initialSettings: StoreSettings;
  children: React.ReactNode;
}) {
  const [user, setUser] = useState<CurrentUser | null>(null);
  const [authLoading, setAuthLoading] = useState(true);
  const [cart, setCart] = useState<CartDto | null>(null);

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
      // ignore if backend offline
    }
  }, []);

  const logout = useCallback(async () => {
    await fetch("/api/auth/session", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ action: "logout" })
    });
    setUser(null);
    await refreshCart();
  }, [refreshCart]);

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
        user,
        isAdmin,
        authLoading,
        cart,
        refreshUser,
        refreshCart,
        logout,
        setUserDirect: setUser
      }}
    >
      {children}
    </AppContext.Provider>
  );
}

export function useApp() {
  const ctx = useContext(AppContext);
  if (!ctx) throw new Error("useApp must be used within AppProvider");
  return ctx;
}
