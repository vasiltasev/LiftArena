import { fileURLToPath, URL } from 'node:url';
import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import { loadEnv, type Plugin } from 'vite';
import { defineConfig } from 'vitest/config';
import { cloudflareHeadersFile, securityHeaders } from './security-headers';

/**
 * Writes Cloudflare Pages' `_headers` file (CSP and other security headers) into the build, for the addresses this build
 * talks to: VITE_API_URL and VITE_STORAGE_URL (the blob storage account).
 */
function headersFile(headers: Record<string, string>): Plugin {
  return {
    name: 'liftarena-security-headers',
    apply: 'build',
    generateBundle() {
      this.emitFile({ type: 'asset', fileName: '_headers', source: cloudflareHeadersFile(headers) });
    },
  };
}

/**
 * Vite builds and serves the app; Vitest reads the same file, so tests resolve imports exactly like the app does.
 *
 * API calls: in development the app calls its own origin (`/api/...`) and the dev server proxies them to the .NET API
 * on port 5080, so the browser never makes a cross-origin request and the API needs no CORS setup locally. A deployed
 * build sets VITE_API_URL to the API's address instead.
 */
export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), 'VITE_');
  // Locally the API is proxied (same origin) and storage is Azurite, whose links use 127.0.0.1.
  const headers = securityHeaders({ apiUrl: env.VITE_API_URL, storageUrl: env.VITE_STORAGE_URL ?? 'http://127.0.0.1:10000' });

  return {
    plugins: [react(), tailwindcss(), headersFile(headers)],
    resolve: {
      alias: { '@': fileURLToPath(new URL('./src', import.meta.url)) },
      // packages/shared is linked as source and has its own node_modules (for its own tests). Without this, its
      // generated hooks would import a second copy of TanStack Query / React that can't see this app's providers.
      dedupe: ['react', 'react-dom', '@tanstack/react-query'],
    },
    build: {
      // The entry chunk is the framework every page needs (React DOM, React Router, TanStack Query, i18next): ~160 kB
      // gzipped. Pages are already split into lazy chunks; the warning's 500 kB (minified) default would only nag.
      chunkSizeWarningLimit: 600,
    },
    // `pnpm build && pnpm preview` serves the build with the production headers, to check the CSP in a browser.
    preview: { headers },
    server: {
      port: 5173,
      proxy: {
        '/api': 'http://localhost:5080',
        '/hubs': { target: 'http://localhost:5080', ws: true },
      },
    },
    test: {
      environment: 'jsdom',
      setupFiles: ['./src/test/setup.ts'],
      css: false,
      // Above the 5 s findBy / waitFor limit (src/test/setup.ts): whole user journeys through lazy-loaded routes need
      // more than Vitest's default 5 s on a busy machine, and a lookup timing out should fail with its own message.
      testTimeout: 15_000,
    },
  };
});
