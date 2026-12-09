import '@testing-library/jest-dom/vitest';
import { cleanup, configure } from '@testing-library/react';
import { afterAll, afterEach, beforeAll } from 'vitest';
import { endSession } from '@/auth/session';
import { clearCurrentGym } from '@/gym/currentGym';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { server } from './server';

/**
 * Tests talk to a fake API: MSW intercepts fetch at the network level, so the real generated client, fetcher and
 * TanStack Query all run unchanged. Any request without a handler fails the test (no accidental real calls).
 */
/**
 * findBy… / waitFor wait up to 5 s instead of 1 s. Tests render the real lazy-loaded routes, and the first test in a
 * file pays for loading and transforming those pages; on a busy machine (all JS suites at once, CI) that sometimes took
 * over a second and failed a correct test. Passing tests still finish as soon as the element appears.
 */
configure({ asyncUtilTimeout: 5000 });

beforeAll(() => {
  server.listen({ onUnhandledFrame: 'error' });
  setupApi();
});

afterEach(async () => {
  cleanup();
  server.resetHandlers();
  endSession(); // the access token lives in module memory, which survives between tests
  clearCurrentGym();
  localStorage.clear();
  await i18n.changeLanguage('en');
});

afterAll(() => server.close());
