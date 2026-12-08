import * as SecureStore from 'expo-secure-store';
import { apiFetch } from '@liftarena/shared/api';
import { setupApi } from '@/lib/api';
import { endSession, getAccessToken, getSessionStatus, loadSession, startSession } from './session';

const json = (status: number, body: unknown) => Promise.resolve(new Response(JSON.stringify(body), { status }));

beforeAll(setupApi);
afterEach(async () => {
  await endSession();
  jest.restoreAllMocks();
});

describe('session (ADR 0007, SecureStore)', () => {
  it('stores both tokens in SecureStore', async () => {
    await startSession({ accessToken: 'access-1', refreshToken: 'refresh-1' });

    expect(await SecureStore.getItemAsync('liftarena.accessToken')).toBe('access-1');
    expect(await SecureStore.getItemAsync('liftarena.refreshToken')).toBe('refresh-1');
  });

  it('refreshes once for parallel 401s, stores the rotated tokens and retries', async () => {
    await startSession({ accessToken: 'expired', refreshToken: 'refresh-1' });
    const refreshBodies: string[] = [];
    jest.spyOn(globalThis, 'fetch').mockImplementation((input, init) => {
      const url = String(input);
      if (url.endsWith('/api/v1/auth/refresh')) {
        refreshBodies.push(String(init?.body));
        return json(200, { accessToken: 'access-2', refreshToken: 'refresh-2' });
      }
      const auth = new Headers(init?.headers).get('Authorization');
      return auth === 'Bearer access-2' ? json(200, { ok: true }) : json(401, { code: 'common.unauthorized' });
    });

    await expect(Promise.all([apiFetch('/api/v1/me'), apiFetch('/api/v1/me')])).resolves.toEqual([{ ok: true }, { ok: true }]);

    expect(refreshBodies).toEqual([JSON.stringify({ refreshToken: 'refresh-1' })]);
    expect(await getAccessToken()).toBe('access-2');
    expect(await SecureStore.getItemAsync('liftarena.refreshToken')).toBe('refresh-2');
  });

  it('signs out when the refresh token is refused', async () => {
    await startSession({ accessToken: 'expired', refreshToken: 'reused' });
    jest.spyOn(globalThis, 'fetch').mockImplementation(() => json(401, { code: 'common.unauthorized' }));

    await expect(apiFetch('/api/v1/me')).rejects.toMatchObject({ status: 401 });

    expect(await getAccessToken()).toBeNull();
    expect(await SecureStore.getItemAsync('liftarena.refreshToken')).toBeNull();
  });
});

describe('session status', () => {
  it('is signed in at start when a refresh token is stored, and follows sign-in / sign-out', async () => {
    await SecureStore.setItemAsync('liftarena.refreshToken', 'stored');

    expect(await loadSession()).toBe('signedIn');

    await endSession();
    expect(getSessionStatus()).toBe('signedOut');
    await startSession({ accessToken: 'a', refreshToken: 'r' });
    expect(getSessionStatus()).toBe('signedIn');
  });
});
