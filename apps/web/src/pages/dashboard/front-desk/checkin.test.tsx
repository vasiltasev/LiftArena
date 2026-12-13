import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { accountApi, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = ironPeak.gymId;
const desk = http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
  HttpResponse.json({ gymId, gymUserId: 'gu-desk', roles: ['FrontDesk'], locationIds: ['loc-2'], permissions: ['Members.Read', 'CheckIns.Scan'], gymReadOnly: false }),
);
const location = (id: string, name: string) => ({ id, name, address: null, city: null, timeZone: 'Europe/Skopje', maxCapacity: null, isActive: true, hours: [] });
const ana = { gymUserId: 'gu-1', firstName: 'Ana', lastName: 'Petrovska', photoUrl: null };
const answer = (over: Record<string, unknown>) => ({
  id: crypto.randomUUID(), locationId: 'loc-2', checkedInAt: '2026-12-09T17:05:00Z', method: 'QrFrontDesk', result: 'Allowed', denialReason: null,
  isReentry: false, inGracePeriod: false, person: ana, ...over,
});

function deskApi(onScan: (body: Record<string, unknown>) => Record<string, unknown>, extra: Parameters<typeof server.use> = []) {
  return [
    desk,
    // Centar isn't this person's location: only Aerodrom is offered.
    http.get(api(`/api/v1/gyms/${gymId}/locations`), () => HttpResponse.json([location('loc-1', 'Centar'), location('loc-2', 'Aerodrom')])),
    http.get(api(`/api/v1/gyms/${gymId}/checkins/services`), () => HttpResponse.json([{ id: 's-1', name: 'Gym access' }])),
    http.get(api(`/api/v1/gyms/${gymId}/checkins`), () => HttpResponse.json({ items: [answer({})], nextCursor: null })),
    http.get(api(`/api/v1/gyms/${gymId}/locations/loc-2/occupancy`), () => HttpResponse.json({ locationId: 'loc-2', peopleIn: 42, windowMinutes: 120 })),
    http.post(api(`/api/v1/gyms/${gymId}/checkins/scan`), async ({ request }) => HttpResponse.json(onScan((await request.json()) as Record<string, unknown>))),
    ...extra,
    ...accountApi(),
  ];
}

describe('front desk check-in', () => {
  it('a USB scanner types the code and Enter: green with the name, then ready for the next person', async () => {
    const user = userEvent.setup();
    const scans: Record<string, unknown>[] = [];
    signedIn();
    server.use(...deskApi((body) => {
      scans.push(body);
      return answer({});
    }));
    await renderRoute('/dashboard/front-desk');

    expect(await screen.findByText('42 people in now')).toBeInTheDocument();
    expect(screen.getByRole('combobox', { name: /This desk is at/ })).toHaveValue('loc-2');
    expect(screen.queryByRole('option', { name: 'Centar' })).not.toBeInTheDocument();

    await user.type(screen.getByRole('textbox', { name: 'QR code' }), '1.abc.59366400.E.sig{Enter}');
    expect(await screen.findByText('Welcome in')).toBeInTheDocument();
    expect(scans).toEqual([{ code: '1.abc.59366400.E.sig', locationId: 'loc-2', serviceId: 's-1' }]);
    expect(screen.getByRole('textbox', { name: 'QR code' })).toHaveValue(''); // cleared for the next scan

    await waitFor(() => expect(screen.queryByText('Welcome in')).not.toBeInTheDocument(), { timeout: 5000 }); // gone after 3 s
  }, 15_000);

  it('a refusal says why in plain words', async () => {
    const user = userEvent.setup();
    signedIn();
    server.use(...deskApi(() => answer({ result: 'Denied', denialReason: 'WaiverNotSigned' })));
    await renderRoute('/dashboard/front-desk');

    await user.type(await screen.findByRole('textbox', { name: 'QR code' }), 'x{Enter}');
    expect(await screen.findByText('Not allowed')).toBeInTheDocument();
    expect(screen.getByText(/The waiver isn't signed yet/)).toBeInTheDocument();
  });

  it('checks someone in by name from the lookup (dead phone)', async () => {
    const user = userEvent.setup();
    let manual: Record<string, unknown> = {};
    signedIn();
    server.use(
      ...deskApi(() => answer({}), [
        http.get(api(`/api/v1/gyms/${gymId}/members`), () =>
          HttpResponse.json({ items: [{ gymUserId: 'gu-1', userId: 'u-1', firstName: 'Ana', lastName: 'Petrovska', email: 'ana@example.com', phoneNumber: '+38970111222', status: 'Active', roles: ['Member'], joinedAt: '2026-11-01T10:00:00Z', photoUrl: null }], page: 1, pageSize: 8, totalCount: 1 }),
        ),
        http.post(api(`/api/v1/gyms/${gymId}/checkins/manual`), async ({ request }) => {
          manual = (await request.json()) as Record<string, unknown>;
          return HttpResponse.json(answer({ method: 'Manual' }));
        }),
      ]),
    );
    await renderRoute('/dashboard/front-desk');

    await screen.findByRole('textbox', { name: 'QR code' }); // the desk is ready (its field takes the focus once)
    await user.type(screen.getByRole('searchbox'), 'Ana');
    await user.click(await screen.findByRole('button', { name: 'Check in Ana Petrovska' }));
    expect(await screen.findByText('Welcome in')).toBeInTheDocument();
    expect(manual).toEqual({ gymUserId: 'gu-1', locationId: 'loc-2', serviceId: 's-1' });
    expect(within(screen.getAllByRole('status').at(-1)!).getByText('Ana Petrovska')).toBeInTheDocument();
  });
});

describe('front desk without a location (#119)', () => {
  const asRole = (roles: string[], permissions: string[]) =>
    http.get(api(`/api/v1/gyms/${gymId}/me`), () => HttpResponse.json({ gymId, gymUserId: 'gu-x', roles, locationIds: [], permissions, gymReadOnly: false }));
  const deskWith = (me: ReturnType<typeof asRole>, locations: unknown[]) => [
    me,
    http.get(api(`/api/v1/gyms/${gymId}/locations`), () => HttpResponse.json(locations)),
    http.get(api(`/api/v1/gyms/${gymId}/checkins/services`), () => HttpResponse.json([{ id: 's-1', name: 'Gym access' }])),
    ...accountApi(),
  ];

  it('tells the owner of a gym with no open location to add one, with a link', async () => {
    signedIn();
    server.use(...deskWith(asRole(['Owner'], ['Members.Read', 'CheckIns.Scan', 'Locations.Manage']), [{ ...location('loc-1', 'Centar'), isActive: false }]));
    await renderRoute('/dashboard/front-desk');

    expect(await screen.findByText('Add a location first, then you can check people in.')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Settings → Locations' })).toHaveAttribute('href', '/dashboard/settings/locations');
    expect(screen.queryByText(/Ask the owner/)).not.toBeInTheDocument();
  });

  it('tells staff of a gym with no open location to ask the owner', async () => {
    signedIn();
    server.use(...deskWith(asRole(['FrontDesk'], ['Members.Read', 'CheckIns.Scan']), []));
    await renderRoute('/dashboard/front-desk');

    expect(await screen.findByText('This gym has no open location yet. Ask the owner to add one.')).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Settings → Locations' })).not.toBeInTheDocument();
  });

  it('tells staff who work at none of the open locations to ask the owner', async () => {
    signedIn();
    server.use(...deskWith(asRole(['FrontDesk'], ['Members.Read', 'CheckIns.Scan']), [location('loc-1', 'Centar')]));
    await renderRoute('/dashboard/front-desk');

    expect(await screen.findByText(/You aren't assigned to an open location/)).toBeInTheDocument();
  });
});
