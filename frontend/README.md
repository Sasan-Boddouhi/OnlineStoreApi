# Frontend — Clothing Storefront & Turkey Link-Order Portal

Next.js 15 (App Router) + React 19 + TypeScript (strict) + Tailwind CSS RTL frontend powered by **Vazirmatn** and connected to `OnlineStoreApi` via a BFF HttpOnly-cookie proxy (`/api/proxy/[...path]`).

## Features

- **In-stock Clothing & Footwear Storefront:** Home, faceted catalog (`/products`), product detail with variants (`/products/[slug]`), cart (`/cart`), checkout (`/checkout`), OTP & password auth (`/auth`), CMS pages (`/pages/[slug]`), contact form (`/contact`).
- **Buy-for-Me from Turkey (`/turkey`):** Paste product URL (Trendyol, Zara, Mango, etc.), safe server-side inspection with manual fallback, live `TRY`/`USD`/`EUR` rates, clothing weight presets, server-locked quote in **Toman**, instant card-to-card instructions, private receipt upload, and 9-step tracking (`/account/proxy-orders/[id]`).
- **Admin Panel (`/admin`):**
  - `/admin` — KPI overview, pending Turkey receipts, quick FX refresh & clothing preset trigger.
  - `/admin/proxy-orders` — Filter/search, private receipt image preview, Confirm Payment, Reject Receipt, Adjust Quote (auto wallet credit on overpayment), Update Status & tracking codes, Refund (Wallet or Bank).
  - `/admin/exchange-rates` — Live FX market/spread/rounding/override/safe-bounds editor, history modal, and Turkey fee/shipping rule settings.
  - `/admin/orders` — Regular store orders with private bank-transfer receipt preview, confirm, ship, deliver.
  - `/admin/catalog` — Quick category/product creation and price/stock offer editor.
  - `/admin/settings` — Branding, theme colors, `StoreMode`, `EnableProxyOrders`, `BankTransferInstructions` (card/IBAN), and clothing preset button.

## Money Convention

The backend stores and transacts exclusively in **whole Rial**. Every UI display converts Rial to **Toman** (`÷ 10`) and every Toman input converts back to Rial (`× 10`) via `src/lib/money.ts`.

## Local Setup

```bash
cp .env.example .env.local
# Ensure BACKEND_API_URL points to the running ASP.NET Core API (default: http://localhost:5000)

npm install
npm run gen:api    # Regenerates src/types/api.d.ts from ../openapi/v1.json
npm run typecheck
npm run dev        # http://localhost:3000
```

## Production Build

```bash
npm run build
npm run start
```
