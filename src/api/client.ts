// TODO Phase 0/5: on IIS, /api is same-origin (see web.config's reverse-proxy rule), so this should
// stay empty/relative in production. VITE_API_BASE_URL lets local dev point at a directly-running
// backend instead.
import { noteError } from '../issues/context';

const API_BASE_URL = import.meta.env.VITE_API_BASE_URL ?? '';

export class ApiError extends Error {
  status: number;

  constructor(status: number, message: string) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
  }
}

/** The sentence to show for a failed call. The API answers with plain text, `{ error }`, `{ errors }` or a
 * ProblemDetails body; the person must never see the raw JSON (the raw body still goes to the issue reports). */
function readableError(body: string, status: number): string {
  const fallback = `Le serveur a refusé ou n'a pas pu traiter la demande (erreur ${status}).`;
  const text = body.trim();
  if (!text) return fallback;
  try {
    const data: unknown = JSON.parse(text);
    if (typeof data === 'string') return data;
    if (data && typeof data === 'object') {
      // A ProblemDetails "title" alone is only the English HTTP reason ("Not Found"): the fallback says it better.
      const d = data as { error?: unknown; message?: unknown; detail?: unknown; errors?: unknown };
      for (const value of [d.error, d.message, d.detail]) {
        if (typeof value === 'string' && value.trim()) return value;
      }
      const list = d.errors && typeof d.errors === 'object' ? Object.values(d.errors as object).flat() : [];
      const messages = list.filter((v): v is string => typeof v === 'string');
      if (messages.length) return messages.join(' ');
    }
    return fallback;
  } catch {
    // Plain text — unless it is an error page or a stack trace.
    return text.startsWith('<') || text.length > 500 ? fallback : text;
  }
}

/**
 * Thin fetch wrapper. No token is attached — the app relies on Windows Integrated Auth
 * (Negotiate): the browser automatically answers the server's auth challenge with the user's
 * current Windows session credentials, as long as the site is in the browser's trusted/intranet
 * zone. `credentials: 'include'` is what makes the browser send those credentials (and any auth
 * cookies) on each request; without it, cross-origin requests during local dev would silently drop
 * them.
 */
export function createApiClient() {
  async function request<T>(path: string, init?: RequestInit): Promise<T> {
    const method = init?.method ?? 'GET';
    let response: Response;
    try {
      response = await fetch(`${API_BASE_URL}${path}`, {
        ...init,
        credentials: 'include',
        headers: {
          ...(init?.body && !(init.body instanceof FormData) ? { 'Content-Type': 'application/json' } : {}),
          ...init?.headers,
        },
      });
    } catch (err) {
      // A network-level failure (NTLM connection dropped, server restarting…) surfaces as the
      // browser's opaque "Failed to fetch" — say something a person can act on instead.
      noteError({ method, url: path, status: null, message: err instanceof Error ? err.message : String(err) });
      throw new ApiError(0, 'Connexion au serveur interrompue — réessayez dans un instant.');
    }

    if (!response.ok) {
      const text = await response.text().catch(() => '');
      noteError({ method, url: path, status: response.status, message: text || response.statusText });
      throw new ApiError(response.status, readableError(text, response.status));
    }

    if (response.status === 204) {
      return undefined as T;
    }

    return (await response.json()) as T;
  }

  async function getText(path: string): Promise<string> {
    const response = await fetch(`${API_BASE_URL}${path}`, { credentials: 'include' });
    if (!response.ok) throw new ApiError(response.status, readableError(await response.text().catch(() => ''), response.status));
    return response.text();
  }

  return {
    url: (path: string) => `${API_BASE_URL}${path}`,
    getText,
    get: <T>(path: string) => request<T>(path),
    post: <T>(path: string, body?: unknown) =>
      request<T>(path, { method: 'POST', body: body ? JSON.stringify(body) : undefined }),
    put: <T>(path: string, body?: unknown) =>
      request<T>(path, { method: 'PUT', body: body ? JSON.stringify(body) : undefined }),
    delete: <T>(path: string) => request<T>(path, { method: 'DELETE' }),
    // No Content-Type header here — the browser sets multipart/form-data with the right boundary
    // itself from the FormData body. Setting it manually (like the JSON methods above) would omit
    // the boundary parameter and the server couldn't parse the parts.
    postFiles: <T>(path: string, formData: FormData) => request<T>(path, { method: 'POST', body: formData }),
  };
}

export type ApiClient = ReturnType<typeof createApiClient>;
