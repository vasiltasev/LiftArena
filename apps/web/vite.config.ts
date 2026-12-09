import { fileURLToPath, URL } from 'node:url';
import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

/**
 * Vite builds and serves the app; Vitest reads the same file, so tests resolve imports exactly like the app does.
 *
 * API calls: in development the app calls its own origin (`/api/...`) and the dev server proxies them to the .NET API
 * on port 5080, so the browser never makes a cross-origin request and the API needs no CORS setup locally. A deployed
 * build sets VITE_API_URL to the API's address instead.
 */
export default defineConfig({
  plugins: [react(), tailwindcss()],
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
});
