import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { me, signedIn } from '@/test/fixtures';
import { api, server } from '@/test/server';
import { uploadPhoto } from './photo';

const uploadUrl = 'http://localhost:10000/devstoreaccount1/profile-photos/u-1/p-1?sig=abc';

describe('uploadPhoto', () => {
  it('asks for a link, uploads straight to storage, then tells the API which file to use', async () => {
    const calls: string[] = [];
    let blobType = '';
    server.use(
      http.post(api('/api/v1/me/photo/upload-url'), () => {
        calls.push('link');
        return HttpResponse.json({ uploadUrl, fileName: 'u-1/p-1', expiresAt: '2026-12-08T10:05:00Z', maxBytes: 2097152, allowedTypes: ['image/jpeg'] });
      }),
      http.put(uploadUrl, ({ request }) => {
        calls.push('put');
        blobType = request.headers.get('x-ms-blob-type') ?? '';
        return new HttpResponse(null, { status: 201 });
      }),
      http.post(api('/api/v1/me/photo'), async ({ request }) => {
        calls.push(`set ${((await request.json()) as { fileName: string }).fileName}`);
        return HttpResponse.json({ ...me, photoUrl: 'http://localhost:10000/read?sig=x' });
      }),
    );
    signedIn();

    const updated = await uploadPhoto(new Blob(['raw'], { type: 'image/png' }), async () => new Blob(['small'], { type: 'image/jpeg' }));

    expect(calls).toEqual(['link', 'put', 'set u-1/p-1']);
    expect(blobType).toBe('BlockBlob');
    expect(updated.photoUrl).toContain('read');
  });

  it('fails without telling the API when storage refuses the upload', async () => {
    let setCalled = false;
    server.use(
      http.post(api('/api/v1/me/photo/upload-url'), () =>
        HttpResponse.json({ uploadUrl, fileName: 'u-1/p-1', expiresAt: '2026-12-08T10:05:00Z', maxBytes: 1, allowedTypes: [] }),
      ),
      http.put(uploadUrl, () => new HttpResponse(null, { status: 403 })),
      http.post(api('/api/v1/me/photo'), () => {
        setCalled = true;
        return HttpResponse.json(me);
      }),
    );
    signedIn();

    await expect(uploadPhoto(new Blob(['x']), async (b) => b)).rejects.toMatchObject({ status: 403 });
    expect(setCalled).toBe(false);
  });
});
