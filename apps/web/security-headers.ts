/**
 * Security headers for the web app (#205, code review item 12). Cloudflare Pages reads them from `dist/_headers`, which
 * the build writes from this file; `vite preview` sends the same headers, so the policy can be checked locally.
 *
 * Why a strict CSP matters here: the web keeps its refresh token in localStorage (ADR 0007), so an injected script could
 * take over an account. The policy allows scripts only from the app's own origin (the app has no inline scripts) and
 * Stripe.js, and network calls only to the API, its SignalR hub, file storage and Stripe.
 *
 * Stripe (#208, card payments in the member portal) needs exactly what its docs list: its script from js.stripe.com,
 * its iframes (the card fields, 3-D Secure) from js.stripe.com and hooks.stripe.com, and calls to api.stripe.com. The
 * card number is typed inside Stripe's iframe, which our page can't read.
 */

/** Origin of a URL ("https://api.example.com/x" → "https://api.example.com"); empty for none. */
const origin = (url: string | undefined) => {
  if (!url) return '';
  try {
    return new URL(url).origin;
  } catch {
    return '';
  }
};

export function contentSecurityPolicy({ apiUrl, storageUrl }: { apiUrl?: string; storageUrl?: string }): string {
  const api = origin(apiUrl);
  const storage = origin(storageUrl);
  // SignalR uses a WebSocket to the API: the same host with ws:// or wss://.
  const hub = api ? api.replace(/^http/, 'ws') : '';
  const own = (...sources: string[]) => ["'self'", ...sources.filter(Boolean)].join(' ');

  return [
    `default-src 'self'`,
    `script-src 'self' https://js.stripe.com`,
    // React sets style attributes (gym brand colours as CSS variables, chart sizes); heading fonts come from Google Fonts.
    `style-src 'self' 'unsafe-inline' https://fonts.googleapis.com`,
    `font-src 'self' https://fonts.gstatic.com`,
    // Logos, photos and class pictures from storage; QR codes are drawn as data: images; photo previews are blob: URLs.
    `img-src ${own('data:', 'blob:', storage)}`,
    `connect-src ${own(api, hub, storage, 'https://api.stripe.com')}`,
    `frame-src https://js.stripe.com https://hooks.stripe.com`,
    // qr-scanner decodes in a worker.
    `worker-src 'self' blob:`,
    `media-src 'self' blob:`,
    `object-src 'none'`,
    `base-uri 'self'`,
    `form-action 'self'`,
    `frame-ancestors 'none'`,
  ].join('; ');
}

export function securityHeaders(options: { apiUrl?: string; storageUrl?: string }): Record<string, string> {
  return {
    'Content-Security-Policy': contentSecurityPolicy(options),
    'X-Content-Type-Options': 'nosniff',
    'Referrer-Policy': 'strict-origin-when-cross-origin',
    // The front desk and kiosk scan QR codes with the camera; nothing else needs device features.
    'Permissions-Policy': 'camera=(self), microphone=(), geolocation=(), payment=()',
    'Cross-Origin-Opener-Policy': 'same-origin',
  };
}

/** The `_headers` file format of Cloudflare Pages: a path pattern, then indented `Name: value` lines. */
export function cloudflareHeadersFile(headers: Record<string, string>): string {
  return ['/*', ...Object.entries(headers).map(([name, value]) => `  ${name}: ${value}`), ''].join('\n');
}
