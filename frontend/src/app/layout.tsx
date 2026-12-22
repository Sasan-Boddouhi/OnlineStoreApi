import type { Metadata } from "next";
import { Vazirmatn } from "next/font/google";
import "./globals.css";
import { AppProvider } from "@/components/AppProvider";
import { SiteHeader } from "@/components/SiteHeader";
import { SiteFooter } from "@/components/SiteFooter";
import {
  getServerCategoriesTree,
  getServerExchangeRates,
  getServerStoreSettings
} from "@/lib/server-api";

const vazirmatn = Vazirmatn({
  subsets: ["arabic", "latin"],
  weight: ["400", "500", "600", "700", "800", "900"],
  variable: "--font-vazirmatn",
  display: "swap"
});

export async function generateMetadata(): Promise<Metadata> {
  const settings = await getServerStoreSettings();
  return {
    title: settings.seoTitle || `${settings.storeName} | فروشگاه پوشاک، کفش و خرید از ترکیه`,
    description:
      settings.seoDescription ||
      settings.tagline ||
      "فروشگاه آنلاین پوشاک و کفش اصل به همراه سرویس سفارش مستقیم با لینک از ترندیول، زارا، منگو و برندهای ترکیه"
  };
}

function hexToRgbTriplet(hex: string | null | undefined, fallback: string): string {
  if (!hex) return fallback;
  const clean = hex.trim().replace(/^#/, "");
  const full = clean.length === 3 ? clean.split("").map((c) => c + c).join("") : clean;
  if (!/^[0-9a-fA-F]{6}$/.test(full)) return fallback;
  const r = parseInt(full.slice(0, 2), 16);
  const g = parseInt(full.slice(2, 4), 16);
  const b = parseInt(full.slice(4, 6), 16);
  return `${r} ${g} ${b}`;
}

export default async function RootLayout({ children }: { children: React.ReactNode }) {
  const [settings, rates, categories] = await Promise.all([
    getServerStoreSettings(),
    getServerExchangeRates(),
    getServerCategoriesTree()
  ]);

  const primary = settings.primaryColor || "#9E1B32";
  const secondary = settings.secondaryColor || "#111111";
  const themeVars = {
    "--brand-primary": primary,
    "--brand-primary-rgb": hexToRgbTriplet(primary, "158 27 50"),
    "--brand-secondary": secondary,
    "--brand-secondary-rgb": hexToRgbTriplet(secondary, "17 17 17")
  } as React.CSSProperties;

  return (
    <html lang="fa" dir="rtl" className={vazirmatn.variable} style={themeVars}>
      <body className="min-h-screen font-sans antialiased">
        <AppProvider initialSettings={settings} initialCategories={categories}>
          <div className="flex min-h-screen flex-col">
            <SiteHeader rates={rates} />
            <main className="flex-1">{children}</main>
            <SiteFooter />
          </div>
        </AppProvider>
      </body>
    </html>
  );
}
