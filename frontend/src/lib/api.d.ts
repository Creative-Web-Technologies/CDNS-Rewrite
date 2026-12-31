export interface ApiError extends Error {
  status?: number;
  details?: unknown;
  title?: string;
  alertType?: string;
  code?: string;
  // The whole error body; a 409 conflict carries the current row as `item`.
  data?: unknown;
}

export function apiRequest<T = unknown>(
  url: string,
  options?: RequestInit,
): Promise<T>;

export function apiGet<T = unknown>(url: string): Promise<T>;

export function apiGetBlob(url: string): Promise<Blob>;

export function apiPost<T = unknown>(
  url: string,
  body: unknown,
  headers?: Record<string, string>,
): Promise<T>;

export function apiMutation<T = unknown>(
  url: string,
  method: "POST" | "PUT" | "PATCH" | "DELETE",
  body?: unknown,
): Promise<T>;

export function apiUpload<T = unknown>(url: string, formData: FormData): Promise<T>;
