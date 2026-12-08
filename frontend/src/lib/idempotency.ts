/**
 * A fresh UUID that identifies one "submit intent". It travels in the Idempotency-Key header;
 * if the same key reaches the server twice (double click, retry after a lost response) the
 * server returns the first result instead of taking the money a second time.
 */
export function newIdempotencyKey(): string {
  if (typeof crypto.randomUUID === 'function') return crypto.randomUUID()

  // crypto.randomUUID only exists on https:// and localhost. Opening the app by LAN address
  // (http://192.168.x.x) still works thanks to this fallback built on getRandomValues.
  const bytes = crypto.getRandomValues(new Uint8Array(16))
  bytes[6] = (bytes[6] & 0x0f) | 0x40
  bytes[8] = (bytes[8] & 0x3f) | 0x80
  const hex = Array.from(bytes, (byte) => byte.toString(16).padStart(2, '0')).join('')
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`
}
