import { cookies } from "next/headers";

export const ACCESS_COOKIE = "os_access_token";
export const REFRESH_COOKIE = "os_refresh_token";
export const DEVICE_COOKIE = "os_device_id";
export const CART_SESSION_COOKIE = "os_cart_session";

const isProd = process.env.NODE_ENV === "production";

export async function getOrCreateDeviceId(): Promise<string> {
  const store = await cookies();
  return store.get(DEVICE_COOKIE)?.value || "web-browser";
}

export async function setAuthCookies(accessToken: string, refreshToken: string, deviceId?: string) {
  const store = await cookies();
  store.set(ACCESS_COOKIE, accessToken, {
    httpOnly: true,
    sameSite: "lax",
    secure: isProd,
    path: "/",
    maxAge: 60 * 60 * 2
  });
  store.set(REFRESH_COOKIE, refreshToken, {
    httpOnly: true,
    sameSite: "lax",
    secure: isProd,
    path: "/",
    maxAge: 60 * 60 * 24 * 30
  });
  if (deviceId) {
    store.set(DEVICE_COOKIE, deviceId, {
      httpOnly: true,
      sameSite: "lax",
      secure: isProd,
      path: "/",
      maxAge: 60 * 60 * 24 * 365
    });
  }
}

export async function clearAuthCookies() {
  const store = await cookies();
  store.delete(ACCESS_COOKIE);
  store.delete(REFRESH_COOKIE);
}
