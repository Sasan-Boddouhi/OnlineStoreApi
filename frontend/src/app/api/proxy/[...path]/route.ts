import { randomUUID } from "crypto";
import { NextRequest, NextResponse } from "next/server";
import { cookies } from "next/headers";
import { ACCESS_COOKIE, CART_SESSION_COOKIE, DEVICE_COOKIE, REFRESH_COOKIE } from "@/lib/auth-cookies";

const BACKEND_BASE = (process.env.BACKEND_API_URL || "http://localhost:5000").replace(/\/+$/, "");

async function tryRefresh(refreshToken: string, deviceId: string): Promise<{ accessToken: string; refreshToken: string } | null> {
  try {
    const res = await fetch(`${BACKEND_BASE}/api/v1/auth/refresh`, {
      method: "POST",
      headers: { "Content-Type": "application/json", Accept: "application/json" },
      body: JSON.stringify({ refreshToken, deviceId }),
      cache: "no-store"
    });
    if (!res.ok) return null;
    const data = await res.json();
    if (data?.accessToken && data?.refreshToken) {
      return { accessToken: data.accessToken, refreshToken: data.refreshToken };
    }
    return null;
  } catch {
    return null;
  }
}

async function handleProxy(req: NextRequest, ctx: { params: Promise<{ path: string[] }> }) {
  const { path } = await ctx.params;
  if (!path || path.length === 0) {
    return NextResponse.json({ detail: "مسیر نامعتبر است." }, { status: 400 });
  }

  // Only allow /api/v1/... or /uploads/...
  const joined = path.join("/");
  if (!(joined.startsWith("api/v1/") || joined.startsWith("uploads/"))) {
    return NextResponse.json({ detail: "مسیر مجاز نیست." }, { status: 403 });
  }

  const targetUrl = `${BACKEND_BASE}/${joined}${req.nextUrl.search}`;
  const cookieStore = await cookies();
  let accessToken = cookieStore.get(ACCESS_COOKIE)?.value;
  const refreshToken = cookieStore.get(REFRESH_COOKIE)?.value;
  const deviceId = cookieStore.get(DEVICE_COOKIE)?.value || "web-browser";
  let cartSession = cookieStore.get(CART_SESSION_COOKIE)?.value;
  let newCartSessionCreated = false;

  if (!cartSession && joined.startsWith("api/v1/carts")) {
    cartSession = randomUUID();
    newCartSessionCreated = true;
  }

  const rawBody = req.method === "GET" || req.method === "HEAD" ? undefined : await req.arrayBuffer();

  const buildHeaders = (token?: string) => {
    const headers = new Headers();
    const contentType = req.headers.get("content-type");
    if (contentType) headers.set("Content-Type", contentType);
    const accept = req.headers.get("accept");
    if (accept) headers.set("Accept", accept);
    const idempotency = req.headers.get("idempotency-key");
    if (idempotency) headers.set("Idempotency-Key", idempotency);
    if (cartSession) headers.set("X-Cart-Session", cartSession);
    if (token) headers.set("Authorization", `Bearer ${token}`);
    return headers;
  };

  let backendRes = await fetch(targetUrl, {
    method: req.method,
    headers: buildHeaders(accessToken),
    body: rawBody,
    cache: "no-store"
  });

  let refreshedTokens: { accessToken: string; refreshToken: string } | null = null;
  if (backendRes.status === 401 && refreshToken && !joined.startsWith("api/v1/auth/")) {
    refreshedTokens = await tryRefresh(refreshToken, deviceId);
    if (refreshedTokens) {
      accessToken = refreshedTokens.accessToken;
      backendRes = await fetch(targetUrl, {
        method: req.method,
        headers: buildHeaders(accessToken),
        body: rawBody,
        cache: "no-store"
      });
    }
  }

  const resHeaders = new Headers();
  const resContentType = backendRes.headers.get("content-type");
  if (resContentType) resHeaders.set("Content-Type", resContentType);
  const contentDisposition = backendRes.headers.get("content-disposition");
  if (contentDisposition) resHeaders.set("Content-Disposition", contentDisposition);
  resHeaders.set("Cache-Control", joined.includes("/receipt/file") ? "private, no-store" : "no-store");

  const payload = backendRes.status === 204 ? null : await backendRes.arrayBuffer();
  const nextRes = new NextResponse(payload, { status: backendRes.status, headers: resHeaders });

  if (newCartSessionCreated && cartSession) {
    nextRes.cookies.set(CART_SESSION_COOKIE, cartSession, {
      httpOnly: true,
      sameSite: "lax",
      secure: process.env.NODE_ENV === "production",
      path: "/",
      maxAge: 60 * 60 * 24 * 30
    });
  }

  if (refreshedTokens) {
    nextRes.cookies.set(ACCESS_COOKIE, refreshedTokens.accessToken, {
      httpOnly: true,
      sameSite: "lax",
      secure: process.env.NODE_ENV === "production",
      path: "/",
      maxAge: 60 * 60 * 2
    });
    nextRes.cookies.set(REFRESH_COOKIE, refreshedTokens.refreshToken, {
      httpOnly: true,
      sameSite: "lax",
      secure: process.env.NODE_ENV === "production",
      path: "/",
      maxAge: 60 * 60 * 24 * 30
    });
  }

  return nextRes;
}

export { handleProxy as GET, handleProxy as POST, handleProxy as PUT, handleProxy as PATCH, handleProxy as DELETE };
