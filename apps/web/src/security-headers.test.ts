import { describe, expect, it } from 'vitest';
import { cloudflareHeadersFile, contentSecurityPolicy, securityHeaders } from '../security-headers';

describe('security headers', () => {
  it('allows scripts only from the app, and network calls only to the API, its hub and storage', () => {
    const csp = contentSecurityPolicy({ apiUrl: 'https://api.liftarena.example/', storageUrl: 'https://files.blob.core.windows.net/x' });
    const directive = (name: string) => csp.split('; ').find((d) => d.startsWith(`${name} `));

    expect(directive('script-src')).toBe("script-src 'self' https://js.stripe.com"); // only Stripe.js besides the app
    expect(directive('connect-src')).toBe("connect-src 'self' https://api.liftarena.example wss://api.liftarena.example https://files.blob.core.windows.net https://api.stripe.com");
    expect(directive('frame-src')).toBe('frame-src https://js.stripe.com https://hooks.stripe.com');
    expect(directive('img-src')).toBe("img-src 'self' data: blob: https://files.blob.core.windows.net");
    expect(directive('frame-ancestors')).toBe("frame-ancestors 'none'");
    expect(csp).not.toContain('unsafe-eval');
  });

  it('works with the API on the same origin (local proxy) and writes Cloudflare _headers', () => {
    expect(contentSecurityPolicy({})).toContain("connect-src 'self' https://api.stripe.com; ");
    const file = cloudflareHeadersFile(securityHeaders({}));
    expect(file.split('\n')[0]).toBe('/*');
    expect(file).toContain('  X-Content-Type-Options: nosniff');
  });
});
