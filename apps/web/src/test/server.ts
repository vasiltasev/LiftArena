import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';

/** jsdom's origin; the app calls relative /api/... URLs in development and tests (see lib/env.ts). */
export const api = (path: string) => `${window.location.origin}${path}`;

/**
 * The fake API for tests. Each test adds the handlers it needs with `server.use(...)`; the public endpoints every
 * landing page asks for answer by default (demo off, no plans), so tests about other things don't have to.
 */
export const server = setupServer(
  http.get(api('/api/v1/auth/demo'), () => HttpResponse.json({ enabled: false, roles: [] })),
  http.get(api('/api/v1/public/platform-plans'), () => HttpResponse.json([])),
);
