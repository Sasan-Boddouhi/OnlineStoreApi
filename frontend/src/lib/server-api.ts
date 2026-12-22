import { BannerItem, CategoryTreeNode, ExchangeRatePublic, PagedResult, ProductFacetsDto, ProductSummary, ProxyOrderConfig, StoreSettings } from "./api-types";

export const BACKEND_BASE_URL = (process.env.BACKEND_API_URL || "http://localhost:5000").replace(/\/+$/, "");

async function safeGet<T>(path: string, fallback: T): Promise<T> {
  try {
    const res = await fetch(`${BACKEND_BASE_URL}${path}`, {
      cache: "no-store",
      headers: { Accept: "application/json" }
    });
    if (!res.ok) return fallback;
    return (await res.json()) as T;
  } catch {
    return fallback;
  }
}

export const DEFAULT_STORE_SETTINGS: StoreSettings = {
  storeMode: "SingleVendor",
  storeName: "بوتیک مد و خرید از ترکیه",
  tagline: "پوشاک و کفش اصل + سفارش مستقیم با لینک از ترندیول، زارا و منگو",
  primaryColor: "#8F2D3A",
  secondaryColor: "#18181B",
  currencyLabel: "تومان",
  enableCod: false,
  enableBankTransfer: true,
  enableProxyOrders: true,
  updatedAtUtc: new Date(0).toISOString()
};

export async function getServerStoreSettings(): Promise<StoreSettings> {
  return safeGet<StoreSettings>("/api/v1/store/settings", DEFAULT_STORE_SETTINGS);
}

export async function getServerExchangeRates(): Promise<ExchangeRatePublic[]> {
  return safeGet<ExchangeRatePublic[]>("/api/v1/exchange-rates", []);
}

export async function getServerProxyConfig(): Promise<ProxyOrderConfig | null> {
  return safeGet<ProxyOrderConfig | null>("/api/v1/proxy-orders/config", null);
}

export async function getServerCategoriesTree(): Promise<CategoryTreeNode[]> {
  return safeGet<CategoryTreeNode[]>("/api/v1/categories/tree", []);
}

export async function getServerBanners(): Promise<BannerItem[]> {
  return safeGet<BannerItem[]>("/api/v1/storefront/banners", []);
}

export async function getServerProducts(query = "pageNumber=1&pageSize=8"): Promise<PagedResult<ProductSummary>> {
  return safeGet<PagedResult<ProductSummary>>(`/api/v1/products?${query}`, {
    items: [],
    pageNumber: 1,
    pageSize: 8,
    totalCount: 0,
    totalPages: 0,
    hasPrevious: false,
    hasNext: false
  });
}

export async function getServerProductBySlug(slug: string): Promise<ProductSummary | null> {
  return safeGet<ProductSummary | null>(`/api/v1/products/by-slug/${encodeURIComponent(slug)}`, null);
}

export async function getServerProductFacets(query = ""): Promise<ProductFacetsDto | null> {
  return safeGet<ProductFacetsDto | null>(`/api/v1/products/facets${query ? `?${query}` : ""}`, null);
}

export interface StaticPageDto {
  staticPageId: number;
  slug: string;
  title: string;
  contentHtml: string;
  metaTitle?: string | null;
  metaDescription?: string | null;
  isPublished: boolean;
  updatedAtUtc: string;
}

export async function getServerStaticPage(slug: string): Promise<StaticPageDto | null> {
  return safeGet<StaticPageDto | null>(`/api/v1/storefront/pages/${encodeURIComponent(slug)}`, null);
}
