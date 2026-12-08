import { apiFetch } from '@liftarena/shared/api';
import { http, HttpResponse } from 'msw';
import { afterEach, describe, expect, it } from 'vitest';
import { api, server } from '@/test/server';
import { endSession, getAccessToken, isSignedIn, startSession } from './session';
import * as session from './session';

const refreshUrl = api('/api/v1/auth/refresh');
const meUrl = api('/api/v1/me');

/** A protected endpoint that only accepts the given access token. */
function protectedEndpoint(validToken: string) {
  return http.get(meUrl, ({ request }) =>
    request.headers.get('Authorization') === `Bearer ${validToken}`
      ? HttpResponse.json({ ok: true })
      : HttpResponse.json({ code: 'common.unauthorized' }, { status: 401 }),
  );
}

afterEach(() => endSession());

describe('session (ADR 0007)', () => {
  it('keeps the access token in memory only and the refresh token in storage', () => {
    startSession({ accessToken: 'access-1', refreshToken: 'refresh-1' });

    expect(getAccessToken()).toBe('access-1');
    expect(localStorage.getItem('liftarena.refreshToken')).toBe('refresh-1');
    expect(JSON.stringify({ ...localStorage })).not.toContain('access-1');
  });

  it('refreshes an expired access token once, stores the rotated refresh token and retries', async () => {
    const sentRefreshTokens: string[] = [];
    server.use(
      protectedEndpoint('access-2'),
      http.post(refreshUrl, async ({ request }) => {
        const body = (await request.json()) as { refreshToken: string };
        sentRefreshTokens.push(body.refreshToken);
        return HttpResponse.json({ accessToken: 'access-2', refreshToken: 'refresh-2' });
      }),
    );
    startSession({ accessToken: 'expired', refreshToken: 'refresh-1' });

    // Three requests hit 401 together: exactly one refresh (parallel ones would trip reuse detection).
    await expect(Promise.all([apiFetch('/api/v1/me'), apiFetch('/api/v1/me'), apiFetch('/api/v1/me')])).resolves.toHaveLength(3);

    expect(sentRefreshTokens).toEqual(['refresh-1']);
    expect(getAccessToken()).toBe('access-2');
    expect(localStorage.getItem('liftarena.refreshToken')).toBe('refresh-2');
  });

  it('signs out when the server refuses the refresh token (expired, revoked or reused)', async () => {
    server.use(
      protectedEndpoint('never'),
      http.post(refreshUrl, () => HttpResponse.json({ code: 'identity.refresh_token_invalid' }, { status: 401 })),
    );
    startSession({ accessToken: 'expired', refreshToken: 'stolen-and-reused' });

    await expect(apiFetch('/api/v1/me')).rejects.toMatchObject({ status: 401 });

    expect(isSignedIn()).toBe(false);
    expect(localStorage.getItem('liftarena.refreshToken')).toBeNull();
  });

  it('after a reload, restores the access token from the stored refresh token before the first request', async () => {
    const sentRefreshTokens: string[] = [];
    server.use(
      protectedEndpoint('access-after-reload'),
      http.post(refreshUrl, async ({ request }) => {
        sentRefreshTokens.push(((await request.json()) as { refreshToken: string }).refreshToken);
        return HttpResponse.json({ accessToken: 'access-after-reload', refreshToken: 'refresh-2' });
      }),
    );
    // What a reload leaves behind: a stored refresh token, no access token in memory.
    localStorage.setItem('liftarena.refreshToken', 'refresh-1');
    expect(session.getAccessToken()).toBeNull();

    await expect(Promise.all([apiFetch('/api/v1/me'), apiFetch('/api/v1/me')])).resolves.toHaveLength(2);

    expect(sentRefreshTokens).toEqual(['refresh-1']);
    expect(isSignedIn()).toBe(true);
  });

  it.each([
    ['offline', () => HttpResponse.error()],
    ['a server error', () => HttpResponse.json({ code: 'common.unexpected_error' }, { status: 503 })],
    ['a rate limit', () => HttpResponse.json({ code: 'common.too_many_requests' }, { status: 429 })],
  ])('stays signed in when the refresh fails because of %s', async (_, refresh) => {
    server.use(protectedEndpoint('never'), http.post(refreshUrl, refresh));
    startSession({ accessToken: 'expired', refreshToken: 'refresh-1' });

    await expect(apiFetch('/api/v1/me')).rejects.toMatchObject({ status: 0, code: 'common.network_error' });

    expect(isSignedIn()).toBe(true);
    expect(localStorage.getItem('liftarena.refreshToken')).toBe('refresh-1');
  });
});
