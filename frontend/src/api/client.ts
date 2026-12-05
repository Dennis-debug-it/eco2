/** RFC 9457 problem returned by the API, with its stable machine-readable code. */
export class ApiError extends Error {
  constructor(
    public readonly status: number,
    public readonly code: string,
    message: string,
    public readonly fieldErrors: Record<string, string[]> = {},
  ) {
    super(message);
    this.name = "ApiError";
  }
}

/** Where the access token is kept for the browser tab's lifetime. Read on every request, so a reload stays signed in. */
export const TOKEN_KEY = "ecosys.finance.token";

let onUnauthorized: () => void = () => {};

export function onSessionExpired(handler: () => void) {
  onUnauthorized = handler;
}

type Query = Record<string, string | number | boolean | null | undefined>;

export function withQuery(path: string, query?: Query): string {
  if (!query) return path;
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(query)) {
    if (value !== undefined && value !== null && value !== "") params.set(key, String(value));
  }
  const text = params.toString();
  return text ? `${path}?${text}` : path;
}

async function request<T>(method: string, path: string, body?: unknown, query?: Query): Promise<T> {
  const headers: Record<string, string> = { Accept: "application/json" };
  const token = sessionStorage.getItem(TOKEN_KEY);
  if (token) headers.Authorization = `Bearer ${token}`;
  let payload: BodyInit | undefined;
  if (body instanceof FormData) payload = body;
  else if (body !== undefined) {
    headers["Content-Type"] = "application/json";
    payload = JSON.stringify(body);
  }

  const response = await fetch(withQuery(path, query), { method, headers, body: payload });
  if (response.status === 401 && token) {
    onUnauthorized();
    throw new ApiError(401, "unauthorized", "Your session has ended. Sign in again.");
  }
  if (response.status === 204) return undefined as T;
  const text = await response.text();
  const data = text ? safeJson(text) : undefined;
  if (!response.ok) throw toError(response.status, data);
  return data as T;
}

function safeJson(text: string): unknown {
  try {
    return JSON.parse(text);
  } catch {
    return text;
  }
}

function toError(status: number, data: unknown): ApiError {
  if (data && typeof data === "object") {
    const problem = data as { code?: string; title?: string; detail?: string; errors?: Record<string, string[]> };
    const fields = problem.errors ?? {};
    const fieldText = Object.values(fields).flat().join(" ");
    return new ApiError(status, problem.code ?? String(status), problem.detail || fieldText || problem.title || "The request failed.", fields);
  }
  if (status === 403) return new ApiError(status, "forbidden", "You do not have permission to do this.");
  return new ApiError(status, String(status), typeof data === "string" && data ? data : `The request failed (${status}).`);
}

export const api = {
  get: <T>(path: string, query?: Query) => request<T>("GET", path, undefined, query),
  post: <T>(path: string, body?: unknown, query?: Query) => request<T>("POST", path, body ?? {}, query),
  put: <T>(path: string, body: unknown) => request<T>("PUT", path, body),
  delete: <T = void>(path: string) => request<T>("DELETE", path),
  upload: <T>(path: string, file: File, query?: Query) => {
    const form = new FormData();
    form.append("file", file);
    return request<T>("POST", path, form, query);
  },
};
