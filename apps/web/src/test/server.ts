import { setupServer } from 'msw/node';

/** The fake API for tests. Each test adds the handlers it needs with `server.use(...)`. */
export const server = setupServer();

/** jsdom's origin; the app calls relative /api/... URLs in development and tests (see lib/env.ts). */
export const api = (path: string) => `${window.location.origin}${path}`;
