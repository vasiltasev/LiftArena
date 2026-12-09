import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { accountApi, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = ironPeak.gymId;
const owner = http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
  HttpResponse.json({ gymId, gymUserId: 'gu-1', roles: ['Owner'], locationIds: [], permissions: ['Gym.Read', 'Settings.Manage', 'Kiosks.Manage', 'CheckIns.Scan'], gymReadOnly: false }),
);
const location = { id: 'loc-1', name: 'Centar', address: null, city: null, timeZone: 'Europe/Skopje', maxCapacity: null, isActive: true, hours: [] };
const kiosk = (over: Record<string, unknown> = {}) => ({ id: 'k-1', name: 'Main entrance', locationId: 'loc-1', serviceId: null, isPaired: true, pairedAt: '2026-12-09T10:00:00Z', lastSeenAt: null, revokedAt: null, ...over });

describe('Settings → Kiosks', () => {
  it('registers a kiosk and shows the pairing code, and revokes one after confirming', async () => {
    const user = userEvent.setup();
    let registered: Record<string, unknown> = {};
    let revoked = false;
    signedIn();
    server.use(
      owner,
      http.get(api(`/api/v1/gyms/${gymId}/locations`), () => HttpResponse.json([location])),
      http.get(api(`/api/v1/gyms/${gymId}/checkins/services`), () => HttpResponse.json([{ id: 's-1', name: 'Gym access' }])),
      http.get(api(`/api/v1/gyms/${gymId}/devices`), () => HttpResponse.json([kiosk({ revokedAt: revoked ? '2026-12-09T11:00:00Z' : null })])),
      http.post(api(`/api/v1/gyms/${gymId}/devices`), async ({ request }) => {
        registered = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json({ kiosk: kiosk({ id: 'k-2', name: 'Pool door', isPaired: false }), pairing: { code: '042917', expiresAt: '2026-12-09T12:10:00Z' } }, { status: 201 });
      }),
      http.delete(api(`/api/v1/gyms/${gymId}/devices/k-1`), () => {
        revoked = true;
        return new HttpResponse(null, { status: 204 });
      }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/settings/kiosks');

    expect(await screen.findByText('Main entrance')).toBeInTheDocument();
    expect(screen.getByText('Paired')).toBeInTheDocument();
    await user.type(screen.getByRole('textbox', { name: 'Name' }), 'Pool door');
    await user.click(screen.getByRole('button', { name: 'Register and get a code' }));

    expect(await screen.findByText('042917')).toBeInTheDocument();
    expect(screen.getByText(/On the tablet, open http:\/\/localhost:\d+\/kiosk/)).toBeInTheDocument();
    expect(registered).toEqual({ name: 'Pool door', locationId: 'loc-1', serviceId: null });

    await user.click(screen.getByRole('button', { name: 'Revoke' }));
    await user.click(await screen.findByRole('button', { name: 'Revoke Main entrance' }));
    await waitFor(() => expect(screen.getByText('Revoked')).toBeInTheDocument());
  });
});
