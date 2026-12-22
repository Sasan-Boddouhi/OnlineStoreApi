export interface ApiErrorPayload {
  status: number;
  code?: string;
  title?: string;
  detail?: string;
  errors?: Record<string, string[]>;
}

export class ApiError extends Error {
  status: number;
  code?: string;
  errors?: Record<string, string[]>;

  constructor(payload: ApiErrorPayload) {
    const firstFieldError = payload.errors ? Object.values(payload.errors).flat()[0] : undefined;
    super(payload.detail || firstFieldError || payload.title || "خطا در برقراری ارتباط با سرور");
    this.status = payload.status;
    this.code = payload.code;
    this.errors = payload.errors;
  }
}

export function proxyPath(backendPath: string): string {
  const clean = backendPath.startsWith("/") ? backendPath.slice(1) : backendPath;
  return `/api/proxy/${clean}`;
}

export async function apiRequest<T>(
  backendPath: string,
  options: RequestInit = {}
): Promise<T> {
  const headers = new Headers(options.headers);
  if (!(options.body instanceof FormData) && options.body && !headers.has("Content-Type")) {
    headers.set("Content-Type", "application/json");
  }
  headers.set("Accept", "application/json");

  const res = await fetch(proxyPath(backendPath), {
    ...options,
    headers,
    credentials: "include",
    cache: "no-store"
  });

  if (res.status === 204) return undefined as T;

  const contentType = res.headers.get("content-type") || "";
  const isJson = contentType.includes("json");
  const body = isJson ? await res.json().catch(() => null) : await res.text().catch(() => "");

  if (!res.ok) {
    if (isJson && body && typeof body === "object") {
      throw new ApiError({
        status: res.status,
        code: body.code,
        title: body.title,
        detail: body.detail || body.message,
        errors: body.errors
      });
    }
    throw new ApiError({
      status: res.status,
      detail: typeof body === "string" && body.trim() ? body : "درخواست ناموفق بود."
    });
  }

  return body as T;
}

export function getReceiptPreviewUrl(apiReceiptPath: string | null | undefined): string | null {
  if (!apiReceiptPath) return null;
  if (apiReceiptPath.startsWith("http://") || apiReceiptPath.startsWith("https://")) return apiReceiptPath;
  if (apiReceiptPath.startsWith("/api/v1/")) return proxyPath(apiReceiptPath);
  return apiReceiptPath;
}
