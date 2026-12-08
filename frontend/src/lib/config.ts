declare global {
  interface Window {
    __APP_CONFIG__?: { apiBaseUrl?: string }
  }
}

/**
 * Where the backend lives. Looked up in this order:
 *   1. window.__APP_CONFIG__.apiBaseUrl - set at RUN time by the Docker image (API_BASE_URL);
 *   2. VITE_API_BASE_URL                - set at BUILD/dev time (.env file);
 *   3. http://localhost:8080            - the address fixed by the assignment brief.
 */
export function resolveApiBaseUrl(runtime: string | undefined, buildTime: string | undefined): string {
  const chosen = [runtime, buildTime].find((value) => typeof value === 'string' && value.trim() !== '')
  return (chosen ?? 'http://localhost:8080').trim().replace(/\/+$/, '')
}

export const API_BASE_URL = resolveApiBaseUrl(
  typeof window === 'undefined' ? undefined : window.__APP_CONFIG__?.apiBaseUrl,
  import.meta.env?.VITE_API_BASE_URL as string | undefined,
)
