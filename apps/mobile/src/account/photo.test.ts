import { setupApi } from '@/lib/api';
import { startSession, endSession } from '@/auth/session';
import { fakeApi, on } from '@/test/render';
import { uploadPhoto } from './photo';

beforeAll(setupApi);
afterEach(async () => {
  jest.restoreAllMocks();
  await endSession();
});

describe('uploadPhoto', () => {
  it('gets a link, uploads to storage at an address the phone can reach, then tells the API', async () => {
    await startSession({ accessToken: 'a', refreshToken: 'r' });
    const requests = fakeApi(
      (request) => (request.url.startsWith('file://') ? { status: 200, body: 'jpeg-bytes' } : undefined),
      on('POST', '/api/v1/me/photo/upload-url', {
        status: 200,
        body: { uploadUrl: 'http://127.0.0.1:10000/devstoreaccount1/profile-photos/u/p?sig=x', fileName: 'u/p', expiresAt: '', maxBytes: 1, allowedTypes: [] },
      }),
      on('PUT', /\/profile-photos\/u\/p$/, { status: 201 }),
      on('POST', '/api/v1/me/photo', { status: 200, body: { photoUrl: 'http://127.0.0.1:10000/read' } }),
    );

    const updated = await uploadPhoto('file:///cache/photo.jpg');

    const put = requests.find((r) => r.method === 'PUT')!;
    expect(new URL(put.url).hostname).not.toBe('127.0.0.1'); // rewritten to the dev PC's address
    expect(requests.map((r) => r.method + ' ' + new URL(r.url).pathname).slice(1)).toEqual([
      'POST /api/v1/me/photo/upload-url',
      'PUT /devstoreaccount1/profile-photos/u/p',
      'POST /api/v1/me/photo',
    ]);
    expect(requests.at(-1)?.body).toEqual({ fileName: 'u/p' });
    expect(updated.photoUrl).toContain('read');
  });
});
