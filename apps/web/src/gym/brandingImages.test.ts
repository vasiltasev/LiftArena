import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { brandingOf, signedIn } from '@/test/fixtures';
import { api, server } from '@/test/server';
import { uploadBrandingImage } from './brandingImages';

const gymId = 'g-1';
const uploadUrl = 'http://localhost:10000/devstoreaccount1/uploads/gyms/g-1/f-1?sig=abc';

describe('uploadBrandingImage', () => {
  it.each(['logo', 'hero'] as const)('%s: resizes, uploads straight to storage, then tells the API which file to use', async (image) => {
    const calls: string[] = [];
    const resizedFor: string[] = [];
    server.use(
      http.post(api(`/api/v1/gyms/${gymId}/branding/upload-url`), () => {
        calls.push('link');
        return HttpResponse.json({ uploadUrl, fileName: 'gyms/g-1/f-1', expiresAt: '2026-12-09T10:05:00Z', maxBytes: { logo: 1, hero: 3 }, allowedTypes: [] });
      }),
      http.put(uploadUrl, async ({ request }) => {
        calls.push(`put ${await request.text()}`);
        return new HttpResponse(null, { status: 201 });
      }),
      http.put(api(`/api/v1/gyms/${gymId}/branding/${image}`), async ({ request }) => {
        calls.push(`set ${((await request.json()) as { fileName: string }).fileName}`);
        return HttpResponse.json({ ...brandingOf(), logoUrl: null, heroImageUrl: null });
      }),
    );
    signedIn();

    await uploadBrandingImage(gymId, image, new Blob(['raw']), async (which) => {
      resizedFor.push(which);
      return new Blob(['small'], { type: 'image/png' });
    });

    expect(resizedFor).toEqual([image]);
    expect(calls).toEqual(['link', 'put small', 'set gyms/g-1/f-1']);
  });
});
