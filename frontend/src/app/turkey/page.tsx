import { Suspense } from "react";
import { getServerExchangeRates, getServerProxyConfig } from "@/lib/server-api";
import { TurkeyCalculatorClient } from "@/components/TurkeyCalculatorClient";

export const metadata = {
  title: "سفارش با لینک از ترکیه و محاسبه قیمت به تومان"
};

export default async function TurkeyPage() {
  const [config, rates] = await Promise.all([
    getServerProxyConfig(),
    getServerExchangeRates()
  ]);

  return (
    <Suspense fallback={<div className="mx-auto max-w-7xl px-4 py-16 text-center text-sm text-ink-muted">در حال بارگذاری محاسبه‌گر...</div>}>
      <TurkeyCalculatorClient initialConfig={config} initialRates={rates} />
    </Suspense>
  );
}
