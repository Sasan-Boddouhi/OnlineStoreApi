"use client";

import { useState } from "react";
import { Loader2, Send } from "lucide-react";
import { apiRequest, ApiError } from "@/lib/client-api";

export default function ContactPage() {
  const [fullName, setFullName] = useState("");
  const [phoneNumber, setPhoneNumber] = useState("");
  const [email, setEmail] = useState("");
  const [subject, setSubject] = useState("");
  const [message, setMessage] = useState("");
  const [loading, setLoading] = useState(false);
  const [done, setDone] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setLoading(true);
    setError(null);
    try {
      await apiRequest("/api/v1/storefront/contact", {
        method: "POST",
        body: JSON.stringify({ fullName, phoneNumber, email: email || null, subject, message })
      });
      setDone(true);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "ارسال پیام ناموفق بود.");
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="mx-auto max-w-2xl px-4 py-12">
      <div className="card p-6 sm:p-8">
        <h1 className="text-2xl font-black text-ink">تماس با ما و پشتیبانی</h1>
        <p className="mt-1 text-sm text-ink-muted">سؤالی دربارهٔ سایز، موجودی یا سفارش از ترکیه دارید؟ پیام بگذارید.</p>

        {done ? (
          <div className="mt-6 rounded-xl bg-emerald-50 p-5 text-sm font-semibold text-emerald-800">
            پیام شما با موفقیت ثبت شد؛ کارشناسان ما در کوتاه‌ترین زمان تماس می‌گیرند.
          </div>
        ) : (
          <form onSubmit={handleSubmit} className="mt-6 space-y-4">
            <div className="grid gap-4 sm:grid-cols-2">
              <input required placeholder="نام و نام خانوادگی" value={fullName} onChange={(e) => setFullName(e.target.value)} className="input-field" />
              <input required dir="ltr" placeholder="0912..." value={phoneNumber} onChange={(e) => setPhoneNumber(e.target.value)} className="input-field text-left" />
            </div>
            <input dir="ltr" type="email" placeholder="ایمیل (اختیاری)" value={email} onChange={(e) => setEmail(e.target.value)} className="input-field text-left" />
            <input required placeholder="موضوع" value={subject} onChange={(e) => setSubject(e.target.value)} className="input-field" />
            <textarea required rows={4} placeholder="متن پیام..." value={message} onChange={(e) => setMessage(e.target.value)} className="input-field" />
            {error && <div className="rounded-xl bg-red-50 p-3 text-xs text-red-700">{error}</div>}
            <button type="submit" disabled={loading} className="btn-primary w-full">
              {loading ? <Loader2 className="h-4 w-4 animate-spin" /> : <Send className="h-4 w-4" />}
              ارسال پیام
            </button>
          </form>
        )}
      </div>
    </div>
  );
}
