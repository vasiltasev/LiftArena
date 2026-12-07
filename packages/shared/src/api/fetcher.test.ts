import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError, apiFetch, configureApi } from './fetcher';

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

  it('reports a network failure and calls onUnauthorized on 401', async () => {
    const onUnauthorized = vi.fn();
    configureApi({ baseUrl: 'http://api.test', onUnauthorized });

    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('Failed to fetch')));
    await expect(apiFetch('/x')).rejects.toMatchObject({ status: 0, code: 'common.network_error' });

    vi.stubGlobal('fetch', respond(401, { code: 'common.unauthorized' }));
    await expect(apiFetch('/x')).rejects.toMatchObject({ status: 401 });
    expect(onUnauthorized).toHaveBeenCalledOnce();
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
      return true;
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

  it('gives up when the refresh fails, and never refreshes for anonymous requests', async () => {
    vi.stubGlobal('fetch', respond(401, { code: 'common.unauthorized' }));
    const refreshAccessToken = vi.fn().mockResolvedValue(false);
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
});
