import { randomUUID } from "crypto";
import { NextRequest, NextResponse } from "next/server";
import { cookies } from "next/headers";
import { ACCESS_COOKIE, CART_SESSION_COOKIE, clearAuthCookies, DEVICE_COOKIE, REFRESH_COOKIE, setAuthCookies } from "@/lib/auth-cookies";

const BACKEND_BASE = (process.env.BACKEND_API_URL || "http://localhost:5000").replace(/\/+$/, "");

async function mergeGuestCart(accessToken: string, cartSession?: string) {
  if (!cartSession) return;
  try {
    await fetch(`${BACKEND_BASE}/api/v1/carts/merge`, {
      method: "POST",
      headers: {
        Authorization: `Bearer ${accessToken}`,
        "X-Cart-Session": cartSession
      },
      cache: "no-store"
    });
  } catch {
    // Non-fatal
  }
}

export async function POST(req: NextRequest) {
  const body = await req.json().catch(() => ({}));
  const action = String(body.action || "login");
  const cookieStore = await cookies();
  const deviceId = cookieStore.get(DEVICE_COOKIE)?.value || randomUUID();
  const cartSession = cookieStore.get(CART_SESSION_COOKIE)?.value;

  if (action === "logout") {
    const refreshToken = cookieStore.get(REFRESH_COOKIE)?.value;
    const accessToken = cookieStore.get(ACCESS_COOKIE)?.value;
    if (refreshToken && accessToken) {
      await fetch(`${BACKEND_BASE}/api/v1/auth/logout`, {
        method: "POST",
        headers: { "Content-Type": "application/json", Authorization: `Bearer ${accessToken}` },
        body: JSON.stringify({ refreshToken }),
        cache: "no-store"
      }).catch(() => {});
    }
    await clearAuthCookies();
    return NextResponse.json({ ok: true });
  }

  let endpoint = "/api/v1/auth/login";
  let payload: Record<string, unknown> = {};

  if (action === "login") {
    endpoint = "/api/v1/auth/login";
    payload = { phoneNumber: body.phoneNumber, password: body.password, deviceId };
  } else if (action === "otp-login") {
    endpoint = "/api/v1/auth/otp/login";
    payload = { phoneNumber: body.phoneNumber, code: body.code, deviceId };
  } else if (action === "register") {
    endpoint = "/api/v1/auth/register";
    payload = {
      phoneNumber: body.phoneNumber,
      password: body.password,
      firstName: body.firstName,
      lastName: body.lastName,
      phoneVerificationToken: body.phoneVerificationToken,
      dateOfBirth: body.dateOfBirth || "1375/01/01",
      deviceId
    };
  } else {
    return NextResponse.json({ detail: "عملیات نامعتبر است." }, { status: 400 });
  }

  const res = await fetch(`${BACKEND_BASE}${endpoint}`, {
    method: "POST",
    headers: { "Content-Type": "application/json", Accept: "application/json" },
    body: JSON.stringify(payload),
    cache: "no-store"
  });

  const data = await res.json().catch(() => null);
  if (!res.ok) {
    return NextResponse.json(data || { detail: "ورود ناموفق بود." }, { status: res.status });
  }

  if (data?.accessToken && data?.refreshToken) {
    await setAuthCookies(data.accessToken, data.refreshToken, deviceId);
    await mergeGuestCart(data.accessToken, cartSession);
  }

  const meRes = data?.accessToken
    ? await fetch(`${BACKEND_BASE}/api/v1/auth/me`, {
        headers: { Authorization: `Bearer ${data.accessToken}`, Accept: "application/json" },
        cache: "no-store"
      })
    : null;
  const user = meRes?.ok ? await meRes.json() : null;

  return NextResponse.json({ ok: true, user });
}

export async function GET() {
  const cookieStore = await cookies();
  let accessToken = cookieStore.get(ACCESS_COOKIE)?.value;
  const refreshToken = cookieStore.get(REFRESH_COOKIE)?.value;
  const deviceId = cookieStore.get(DEVICE_COOKIE)?.value || "web-browser";

  if (!accessToken && !refreshToken) {
    return NextResponse.json({ user: null });
  }

  let meRes = accessToken
    ? await fetch(`${BACKEND_BASE}/api/v1/auth/me`, {
        headers: { Authorization: `Bearer ${accessToken}`, Accept: "application/json" },
        cache: "no-store"
      }).catch(() => null)
    : null;

  if ((!meRes || meRes.status === 401) && refreshToken) {
    const refRes = await fetch(`${BACKEND_BASE}/api/v1/auth/refresh`, {
      method: "POST",
      headers: { "Content-Type": "application/json", Accept: "application/json" },
      body: JSON.stringify({ refreshToken, deviceId }),
      cache: "no-store"
    }).catch(() => null);
    if (refRes?.ok) {
      const refData = await refRes.json().catch(() => null);
      if (refData?.accessToken && refData?.refreshToken) {
        accessToken = refData.accessToken;
        await setAuthCookies(refData.accessToken, refData.refreshToken, deviceId);
        meRes = await fetch(`${BACKEND_BASE}/api/v1/auth/me`, {
          headers: { Authorization: `Bearer ${accessToken}`, Accept: "application/json" },
          cache: "no-store"
        }).catch(() => null);
      }
    }
  }

  if (!meRes || !meRes.ok) {
    return NextResponse.json({ user: null });
  }

  const user = await meRes.json();
  return NextResponse.json({ user });
}
