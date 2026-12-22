"use client";

import { Suspense, useState } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import { Loader2, Lock, Smartphone } from "lucide-react";
import { apiRequest, ApiError } from "@/lib/client-api";
import { useApp } from "@/components/AppProvider";

function AuthForm() {
  const router = useRouter();
  const params = useSearchParams();
  const nextUrl = params.get("next") || "/account";
  const { refreshCart, setUserDirect } = useApp();

  const [mode, setMode] = useState<"login" | "otp" | "register">("login");
  const [phoneNumber, setPhoneNumber] = useState("");
  const [password, setPassword] = useState("");
  const [firstName, setFirstName] = useState("");
  const [lastName, setLastName] = useState("");
  const [otpCode, setOtpCode] = useState("");
  const [otpSent, setOtpSent] = useState(false);
  const [verificationToken, setVerificationToken] = useState("");
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [info, setInfo] = useState<string | null>(null);

  const sendOtp = async (purpose: "Login" | "Register") => {
    setLoading(true);
    setError(null);
    setInfo(null);
    try {
      await apiRequest("/api/v1/auth/otp/send", {
        method: "POST",
        body: JSON.stringify({ phoneNumber, purpose })
      });
      setOtpSent(true);
      setInfo("کد تأیید ارسال شد.");
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "ارسال کد ناموفق بود.");
    } finally {
      setLoading(false);
    }
  };

  const verifyRegisterOtp = async () => {
    setLoading(true);
    setError(null);
    try {
      const res = await apiRequest<{ verificationToken: string }>("/api/v1/auth/otp/verify", {
        method: "POST",
        body: JSON.stringify({ phoneNumber, code: otpCode, purpose: "Register" })
      });
      setVerificationToken(res.verificationToken);
      setInfo("شماره تأیید شد؛ نام و رمز عبور را کامل کنید.");
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "کد تأیید نادرست است.");
    } finally {
      setLoading(false);
    }
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setLoading(true);
    setError(null);

    try {
      const payload =
        mode === "login"
          ? { action: "login", phoneNumber, password }
          : mode === "otp"
            ? { action: "otp-login", phoneNumber, code: otpCode }
            : { action: "register", phoneNumber, password, firstName, lastName, phoneVerificationToken: verificationToken };

      const res = await fetch("/api/auth/session", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(payload)
      });
      const data = await res.json().catch(() => ({}));
      if (!res.ok) {
        const firstFieldErr =
          data?.errors && typeof data.errors === "object"
            ? (Object.values(data.errors).flat()[0] as string | undefined)
            : undefined;
        setError(firstFieldErr || data?.detail || data?.message || "ورود یا ثبت‌نام ناموفق بود.");
        return;
      }

      setUserDirect(data.user || null);
      await refreshCart();
      router.push(nextUrl.startsWith("/") ? nextUrl : "/account");
    } catch {
      setError("خطا در ارتباط با سرور.");
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="mx-auto max-w-md px-4 py-12 sm:py-16">
      <div className="card p-6 sm:p-8">
        <h1 className="text-xl font-black text-ink">ورود یا ثبت‌نام</h1>
        <p className="mt-1 text-xs text-ink-muted">برای ثبت سفارش پوشاک یا سفارش با لینک از ترکیه وارد شوید.</p>

        <div className="mt-5 grid grid-cols-3 gap-1.5 rounded-xl bg-surface-subtle p-1 text-xs font-semibold">
          <button type="button" onClick={() => { setMode("login"); setError(null); setInfo(null); }} className={`rounded-lg py-2 ${mode === "login" ? "bg-white text-ink shadow-sm" : "text-ink-muted"}`}>
            با رمز عبور
          </button>
          <button type="button" onClick={() => { setMode("otp"); setOtpSent(false); setError(null); setInfo(null); }} className={`rounded-lg py-2 ${mode === "otp" ? "bg-white text-ink shadow-sm" : "text-ink-muted"}`}>
            کد پیامکی
          </button>
          <button type="button" onClick={() => { setMode("register"); setOtpSent(false); setVerificationToken(""); setError(null); setInfo(null); }} className={`rounded-lg py-2 ${mode === "register" ? "bg-white text-ink shadow-sm" : "text-ink-muted"}`}>
            ثبت‌نام
          </button>
        </div>

        <form onSubmit={handleSubmit} className="mt-6 space-y-4">
          <div>
            <label className="mb-1.5 block text-xs font-semibold text-ink">شماره موبایل</label>
            <div className="relative">
              <Smartphone className="pointer-events-none absolute right-3 top-1/2 h-4 w-4 -translate-y-1/2 text-ink-faint" />
              <input
                required
                dir="ltr"
                value={phoneNumber}
                onChange={(e) => setPhoneNumber(e.target.value)}
                placeholder="09123456789"
                className="input-field pr-9 text-left tabular-nums"
              />
            </div>
          </div>

          {mode === "login" && (
            <div>
              <label className="mb-1.5 block text-xs font-semibold text-ink">رمز عبور</label>
              <div className="relative">
                <Lock className="pointer-events-none absolute right-3 top-1/2 h-4 w-4 -translate-y-1/2 text-ink-faint" />
                <input
                  required
                  type="password"
                  dir="ltr"
                  value={password}
                  onChange={(e) => setPassword(e.target.value)}
                  className="input-field pr-9 text-left"
                />
              </div>
            </div>
          )}

          {mode === "otp" && (
            <div className="space-y-3">
              {!otpSent ? (
                <button type="button" onClick={() => sendOtp("Login")} disabled={loading || !phoneNumber} className="btn-dark w-full">
                  {loading ? <Loader2 className="h-4 w-4 animate-spin" /> : null}
                  ارسال کد ورود
                </button>
              ) : (
                <div>
                  <label className="mb-1.5 block text-xs font-semibold text-ink">کد تأیید پیامکی</label>
                  <input required dir="ltr" value={otpCode} onChange={(e) => setOtpCode(e.target.value)} className="input-field text-center tracking-[0.4em] tabular-nums" />
                </div>
              )}
            </div>
          )}

          {mode === "register" && !verificationToken && (
            <div className="space-y-3">
              {!otpSent ? (
                <button type="button" onClick={() => sendOtp("Register")} disabled={loading || !phoneNumber} className="btn-dark w-full">
                  ارسال کد تأیید شماره
                </button>
              ) : (
                <>
                  <input dir="ltr" value={otpCode} onChange={(e) => setOtpCode(e.target.value)} placeholder="کد ۶ رقمی" className="input-field text-center tracking-[0.3em]" />
                  <button type="button" onClick={verifyRegisterOtp} disabled={loading || !otpCode} className="btn-dark w-full">
                    تأیید کد
                  </button>
                </>
              )}
            </div>
          )}

          {mode === "register" && verificationToken && (
            <>
              <div className="grid grid-cols-2 gap-3">
                <input required placeholder="نام" value={firstName} onChange={(e) => setFirstName(e.target.value)} className="input-field" />
                <input required placeholder="نام خانوادگی" value={lastName} onChange={(e) => setLastName(e.target.value)} className="input-field" />
              </div>
              <input required type="password" dir="ltr" placeholder="رمز عبور (حداقل ۸ کاراکتر)" value={password} onChange={(e) => setPassword(e.target.value)} className="input-field text-left" />
            </>
          )}

          {info && <div className="rounded-xl bg-emerald-50 p-3 text-xs text-emerald-800">{info}</div>}
          {error && <div className="rounded-xl bg-red-50 p-3 text-xs text-red-700">{error}</div>}

          {(mode === "login" || (mode === "otp" && otpSent) || (mode === "register" && verificationToken)) && (
            <button type="submit" disabled={loading} className="btn-primary w-full py-3">
              {loading ? <Loader2 className="h-4 w-4 animate-spin" /> : null}
              {mode === "register" ? "تکمیل ثبت‌نام" : "ورود به حساب"}
            </button>
          )}
        </form>
      </div>
    </div>
  );
}

export default function AuthPage() {
  return (
    <Suspense>
      <AuthForm />
    </Suspense>
  );
}
