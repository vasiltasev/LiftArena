import { act, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it, vi } from 'vitest';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

// The camera: a fake scanner the test can make "see" a code. jsdom has no camera.
const camera = vi.hoisted(() => ({ see: undefined as ((code: string) => void) | undefined }));
vi.mock('qr-scanner', () => ({
  default: class {
    constructor(_video: unknown, onDecode: (result: { data: string }) => void) {
      camera.see = (code) => onDecode({ data: code });
    }
    start = () => Promise.resolve();
    destroy = () => {};
  },
}));

const kiosk = { deviceId: 'dev-1', deviceName: 'Main entrance', gymId: 'g-1', gymSlug: 'iron-peak', gymName: 'Iron Peak' };
const answer = (over: Record<string, unknown>) => ({
  id: 'c-1', locationId: 'loc-1', checkedInAt: '2026-12-09T17:05:00Z', method: 'QrKiosk', result: 'Allowed', denialReason: null,
  isReentry: false, inGracePeriod: false, person: { gymUserId: 'gu-1', firstName: 'Ana', lastName: 'Petrovska', photoUrl: null }, ...over,
});

describe('kiosk mode', () => {
  it('pairs with the 6-digit code, then lets a member in from the camera with the kiosk token', async () => {
    const user = userEvent.setup();
    const headers: (string | null)[] = [];
    server.use(
      http.post(api('/api/v1/kiosk/pair'), async ({ request }) => {
        const { code } = (await request.json()) as { code: string };
        return code === '123456'
          ? HttpResponse.json({ token: 'g.dev.secret', kiosk })
          : HttpResponse.json({ status: 404, code: 'checkin.pairing_code_invalid' }, { status: 404 });
      }),
      http.get(api('/api/v1/kiosk/me'), () => HttpResponse.json(kiosk)),
      http.post(api('/api/v1/kiosk/scan'), ({ request }) => {
        headers.push(request.headers.get('Authorization'));
        return HttpResponse.json(answer({}));
      }),
    );
    await renderRoute('/kiosk');

    const field = await screen.findByRole('textbox', { name: 'Pairing code' });
    await user.type(field, '12-34-50'); // only digits are kept
    await user.click(screen.getByRole('button', { name: 'Pair' }));
    expect(await screen.findByText('That code is wrong or has expired. Get a new one in Settings → Kiosks.')).toBeInTheDocument();
    await user.clear(field);
    await user.type(field, '123456');
    await user.click(screen.getByRole('button', { name: 'Pair' }));

    expect(await screen.findByText('Iron Peak · Main entrance')).toBeInTheDocument();
    expect(JSON.parse(localStorage.getItem('liftarena.kiosk')!)).toMatchObject({ token: 'g.dev.secret' });

    await waitFor(() => expect(camera.see).toBeDefined());
    await act(async () => camera.see!('1.abc.123.E.sig'));
    expect(await screen.findByText('Welcome, Ana!')).toBeInTheDocument();
    expect(headers).toEqual(['Kiosk g.dev.secret']);
    await waitFor(() => expect(screen.getByText('Scan your QR code')).toBeInTheDocument(), { timeout: 5000 }); // back to idle after 3 s
  }, 15_000);

  it('a refusal tells the member why, in their words', async () => {
    const user = userEvent.setup();
    localStorage.setItem('liftarena.kiosk', JSON.stringify({ token: 'g.dev.secret', kiosk }));
    server.use(
      http.get(api('/api/v1/kiosk/me'), () => HttpResponse.json(kiosk)),
      http.post(api('/api/v1/kiosk/scan'), () => HttpResponse.json(answer({ result: 'Denied', denialReason: 'ExpiredCode' }))),
    );
    await renderRoute('/kiosk');

    await user.type(await screen.findByRole('textbox', { name: 'QR code' }), 'old-screenshot{Enter}'); // a USB scanner
    expect(await screen.findByText('Please go to the reception')).toBeInTheDocument();
    expect(screen.getByText('This code has expired. Show the live code in the app, not a screenshot.')).toBeInTheDocument();
  });

  it('a revoked kiosk goes back to pairing and forgets its token', async () => {
    localStorage.setItem('liftarena.kiosk', JSON.stringify({ token: 'g.dev.secret', kiosk }));
    server.use(http.get(api('/api/v1/kiosk/me'), () => HttpResponse.json({ status: 401, code: 'checkin.kiosk_unauthorized' }, { status: 401 })));
    await renderRoute('/kiosk');

    expect(await screen.findByText('This kiosk was revoked or reset. Ask the gym for a new pairing code.')).toBeInTheDocument();
    expect(localStorage.getItem('liftarena.kiosk')).toBeNull();
  });
});
