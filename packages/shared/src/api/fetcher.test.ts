import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError, apiFetch, configureApi, exchangeRefreshToken } from './fetcher';

function respond(status: number, body?: unknown) {
  return vi.fn().mockResolvedValue(new Response(body === undefined ? null : JSON.stringify(body), { status }));
}

afterEach(() => vi.unstubAllGlobals());

describe('apiFetch', () => {
  it('sends base URL, language and token, and returns the body', async () => {
    const fetchMock = respond(200, { name: 'Iron Peak' });
    vi.stubGlobal('fetch', fetchMock);
    configureApi({ baseUrl: 'http://api.test/', getAccessToken: () => 'token-1', getLanguage: () => 'mk' });

    await expect(apiFetch('/api/v1/public/gyms/iron-peak')).resolves.toEqual({ name: 'Iron Peak' });

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(url).toBe('http://api.test/api/v1/public/gyms/iron-peak');
    const headers = new Headers(init.headers);
    expect(headers.get('Accept-Language')).toBe('mk');
    expect(headers.get('Authorization')).toBe('Bearer token-1');
  });

  it('answers 204 No Content with null, which TanStack Query accepts (undefined would fail the query)', async () => {
    vi.stubGlobal('fetch', respond(204));
    configureApi({ baseUrl: 'https://api.test' });

    await expect(apiFetch('/api/v1/gyms/g/cash-drawers/current?locationId=l')).resolves.toBeNull();
  });

  it('returns a CSV file as a Blob instead of parsing it', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('Staff,Hours\nAna,8.00\n', { status: 200, headers: { 'Content-Type': 'text/csv' } })));
    configureApi({ baseUrl: 'https://api.test' });

    const file = await apiFetch<Blob>('/api/v1/gyms/g/timesheets?format=csv');

    expect(file).toBeInstanceOf(Blob);
    expect(await file.text()).toBe('Staff,Hours\nAna,8.00\n');
  });

  it('turns ProblemDetails into an ApiError with the code', async () => {
    vi.stubGlobal('fetch', respond(404, { status: 404, code: 'tenancy.gym_not_found', traceId: 't-1' }));
    configureApi({ baseUrl: 'http://api.test' });

    const error = await apiFetch('/x').catch((e: unknown) => e);
    expect(error).toBeInstanceOf(ApiError);
    expect(error).toMatchObject({ status: 404, code: 'tenancy.gym_not_found', traceId: 't-1' });
  });

  it('keeps validation errors per field', async () => {
    vi.stubGlobal('fetch', respond(400, { code: 'common.validation_failed', errors: { slug: ['tenancy.slug_invalid'] } }));
    configureApi({ baseUrl: 'http://api.test' });

    const error = (await apiFetch('/x').catch((e: unknown) => e)) as ApiError;
    expect(error.fieldErrors).toEqual({ slug: ['tenancy.slug_invalid'] });
  });

  it('reports a network failure, and calls onUnauthorized only for 401s on signed-in requests', async () => {
    const onUnauthorized = vi.fn();
    configureApi({ baseUrl: 'http://api.test', getAccessToken: () => 'token', onUnauthorized });

    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('Failed to fetch')));
    await expect(apiFetch('/x')).rejects.toMatchObject({ status: 0, code: 'common.network_error' });

    vi.stubGlobal('fetch', respond(401, { code: 'common.unauthorized' }));
    await expect(apiFetch('/x')).rejects.toMatchObject({ status: 401 });
    expect(onUnauthorized).toHaveBeenCalledOnce();

    // A wrong password at login is a 401 too, but nobody was signed in: no sign-out.
    onUnauthorized.mockClear();
    configureApi({ baseUrl: 'http://api.test', getAccessToken: () => null, onUnauthorized });
    vi.stubGlobal('fetch', respond(401, { code: 'identity.invalid_credentials' }));
    await expect(apiFetch('/api/v1/auth/login')).rejects.toMatchObject({ code: 'identity.invalid_credentials' });
    expect(onUnauthorized).not.toHaveBeenCalled();
  });
});

describe('apiFetch token refresh', () => {
  it('refreshes once on 401 and retries with the new token', async () => {
    let token = 'expired';
    const fetchMock = vi
      .fn()
      .mockImplementation((_url: string, init: RequestInit) =>
        Promise.resolve(
          new Headers(init.headers).get('Authorization') === 'Bearer fresh'
            ? new Response(JSON.stringify({ ok: true }), { status: 200 })
            : new Response(JSON.stringify({ code: 'common.unauthorized' }), { status: 401 }),
        ),
      );
    vi.stubGlobal('fetch', fetchMock);
    const refreshAccessToken = vi.fn(async () => {
      token = 'fresh';
      return 'refreshed' as const;
    });
    const onUnauthorized = vi.fn();
    configureApi({ baseUrl: 'http://api.test', getAccessToken: () => token, refreshAccessToken, onUnauthorized });

    // Three requests fail at once: one refresh, then all three succeed.
    await expect(Promise.all([apiFetch('/a'), apiFetch('/b'), apiFetch('/c')])).resolves.toEqual([
      { ok: true },
      { ok: true },
      { ok: true },
    ]);
    expect(refreshAccessToken).toHaveBeenCalledOnce();
    expect(onUnauthorized).not.toHaveBeenCalled();
  });

  it('gives up when the server ends the session, and never refreshes for anonymous requests', async () => {
    vi.stubGlobal('fetch', respond(401, { code: 'common.unauthorized' }));
    const refreshAccessToken = vi.fn().mockResolvedValue('signedOut');
    const onUnauthorized = vi.fn();

    configureApi({ baseUrl: 'http://api.test', getAccessToken: () => 'old', refreshAccessToken, onUnauthorized });
    await expect(apiFetch('/x')).rejects.toMatchObject({ status: 401 });
    expect(refreshAccessToken).toHaveBeenCalledOnce();
    expect(onUnauthorized).toHaveBeenCalledOnce();

    refreshAccessToken.mockClear();
    configureApi({ baseUrl: 'http://api.test', getAccessToken: () => null, refreshAccessToken });
    await expect(apiFetch('/x')).rejects.toMatchObject({ status: 401 });
    expect(refreshAccessToken).not.toHaveBeenCalled();
  });

  it('keeps a caller’s own Authorization (kiosk): no user token, and a 401 neither refreshes nor signs out', async () => {
    const fetchMock = respond(401, { code: 'checkin.kiosk_unauthorized' });
    vi.stubGlobal('fetch', fetchMock);
    const refreshAccessToken = vi.fn();
    const onUnauthorized = vi.fn();
    configureApi({ baseUrl: 'http://api.test', getAccessToken: () => 'user-token', refreshAccessToken, onUnauthorized });

    await expect(apiFetch('/api/v1/kiosk/me', { headers: { Authorization: 'Kiosk g.d.s' } })).rejects.toMatchObject({ code: 'checkin.kiosk_unauthorized' });
    expect(new Headers(fetchMock.mock.calls[0]![1].headers).get('Authorization')).toBe('Kiosk g.d.s');
    expect(refreshAccessToken).not.toHaveBeenCalled();
    expect(onUnauthorized).not.toHaveBeenCalled();
  });

  it('keeps the session when the refresh is unavailable (offline, server error, rate limit)', async () => {
    vi.stubGlobal('fetch', respond(401, { code: 'common.unauthorized' }));
    const refreshAccessToken = vi.fn().mockResolvedValue('unavailable');
    const onUnauthorized = vi.fn();
    configureApi({ baseUrl: 'http://api.test', getAccessToken: () => 'old', refreshAccessToken, onUnauthorized });

    await expect(apiFetch('/x')).rejects.toMatchObject({ status: 0, code: 'common.network_error' });
    expect(onUnauthorized).not.toHaveBeenCalled();

    refreshAccessToken.mockRejectedValue(new Error('boom')); // a throwing refresh is "unavailable" too
    await expect(apiFetch('/x')).rejects.toMatchObject({ status: 0 });
    expect(onUnauthorized).not.toHaveBeenCalled();
  });
});

describe('exchangeRefreshToken', () => {
  it.each([
    [401, 'signedOut'],
    [400, 'signedOut'],
    [429, 'unavailable'],
    [500, 'unavailable'],
    [502, 'unavailable'],
  ] as const)('status %i means %s', async (status, outcome) => {
    vi.stubGlobal('fetch', respond(status, { code: 'x' }));
    await expect(exchangeRefreshToken('http://api.test', 'rt')).resolves.toEqual({ outcome });
  });

  it('is unavailable without an answer, and returns the tokens on success', async () => {
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('Failed to fetch')));
    await expect(exchangeRefreshToken('http://api.test', 'rt')).resolves.toEqual({ outcome: 'unavailable' });

    const fetchMock = respond(200, { accessToken: 'a', refreshToken: 'r' });
    vi.stubGlobal('fetch', fetchMock);
    await expect(exchangeRefreshToken('http://api.test/', 'rt')).resolves.toEqual({
      outcome: 'refreshed',
      tokens: { accessToken: 'a', refreshToken: 'r' },
    });
    expect(fetchMock.mock.calls[0]![0]).toBe('http://api.test/api/v1/auth/refresh');
    expect(JSON.parse(fetchMock.mock.calls[0]![1].body as string)).toEqual({ refreshToken: 'rt' });
  });
});
