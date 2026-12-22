"use client";

import { useRouter } from "next/navigation";
import { useState } from "react";
import { ArrowLeft, Link2 } from "lucide-react";

export function TurkeyLinkHeroBar() {
  const router = useRouter();
  const [url, setUrl] = useState("");

  const onSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    const trimmed = url.trim();
    router.push(trimmed ? `/turkey?url=${encodeURIComponent(trimmed)}` : "/turkey");
  };

  return (
    <form onSubmit={onSubmit} className="mt-6 flex flex-col gap-2.5 sm:flex-row">
      <div className="relative flex-1">
        <Link2 className="pointer-events-none absolute right-3.5 top-1/2 h-4 w-4 -translate-y-1/2 text-ink-faint" />
        <input
          type="url"
          dir="ltr"
          value={url}
          onChange={(e) => setUrl(e.target.value)}
          placeholder="https://www.trendyol.com/... یا لینک زارا، منگو، برشکا"
          className="w-full rounded-xl border border-line bg-white py-3.5 pl-4 pr-10 text-left text-sm text-ink outline-none transition placeholder:text-right placeholder:text-ink-faint focus:border-brand focus:ring-2 focus:ring-brand/15"
        />
      </div>
      <button type="submit" className="btn-primary whitespace-nowrap py-3.5">
        محاسبهٔ قیمت به تومان
        <ArrowLeft className="h-4 w-4" />
      </button>
    </form>
  );
}
