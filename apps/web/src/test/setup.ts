import '@testing-library/jest-dom/vitest';
import { cleanup } from '@testing-library/react';
import { afterAll, afterEach, beforeAll } from 'vitest';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { server } from './server';

/**
 * Tests talk to a fake API: MSW intercepts fetch at the network level, so the real generated client, fetcher and
 * TanStack Query all run unchanged. Any request without a handler fails the test (no accidental real calls).
 */
beforeAll(() => {
  server.listen({ onUnhandledFrame: 'error' });
  setupApi();
});

afterEach(async () => {
  cleanup();
  server.resetHandlers();
  localStorage.clear();
  await i18n.changeLanguage('en');
});

afterAll(() => server.close());
