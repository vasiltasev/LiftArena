import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import type { LocationResponse } from '@liftarena/shared/api';
import { accountApi, ironPeak, signedIn, zenFlow } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = ironPeak.gymId;
const centar: LocationResponse = {
  id: 'loc-centar',
  name: 'Centar',
  address: 'Partizanska 1',
  city: 'Skopje',
  timeZone: 'Europe/Skopje',
  maxCapacity: 80,
  isActive: true,
  hours: [
    { dayOfWeek: 'Monday', intervals: [{ opensTimeLocal: '06:00', closesTimeLocal: '23:00' }] },
    {
      dayOfWeek: 'Tuesday',
      intervals: [
        { opensTimeLocal: '07:00', closesTimeLocal: '12:00' },
        { opensTimeLocal: '16:00', closesTimeLocal: '02:00' },
      ],
    },
    { dayOfWeek: 'Sunday', intervals: [{ opensTimeLocal: '00:00', closesTimeLocal: '00:00' }] },
  ],
  version: 41,
};
const aerodrom: LocationResponse = { ...centar, id: 'loc-aerodrom', name: 'Aerodrom', hours: [] };

function gymApi(roles: string[], permissions: string[], locationIds: string[] = [], gymReadOnly = false) {
  // Specific handlers first: MSW answers with the first one that matches.
  return [
    http.get(api(`/api/v1/gyms/${gymId}/me`), () => HttpResponse.json({ gymId, gymUserId: 'gu-1', roles, locationIds, permissions, gymReadOnly })),
    http.get(api(`/api/v1/gyms/${gymId}/locations`), () => HttpResponse.json([centar, aerodrom])),
    ...accountApi(),
  ];
}

async function open(...handlers: ReturnType<typeof gymApi>) {
  signedIn();
  server.use(...handlers);
  const result = await renderRoute('/dashboard/settings/locations');
  await screen.findByRole('heading', { name: /^Centar/ });
  return result;
}

const card = (name: string) => screen.getByRole('heading', { name: new RegExp(`^${name}`) }).closest('[data-slot="card"]') as HTMLElement;

describe('locations and hours', () => {
  it('shows each location with its hours: split, past midnight, 24 hours; days without hours are closed', async () => {
    await open(...gymApi(['Owner'], ['Locations.Read', 'Locations.Manage', 'LocationHours.Edit']));

    const c = card('Centar');
    expect(within(c).getByText('06:00–23:00')).toBeInTheDocument();
    expect(within(c).getByText('07:00–12:00, 16:00–02:00 (next day)')).toBeInTheDocument();
    expect(within(c).getByText('Open 24 hours')).toBeInTheDocument();
    expect(within(c).getAllByText('Closed')).toHaveLength(4);
    expect(within(c).getByText('Europe/Skopje')).toBeInTheDocument();
  });

  it('lets the owner add a location', async () => {
    let body: Record<string, unknown> = {};
    const user = userEvent.setup();
    await open(
      ...gymApi(['Owner'], ['Locations.Read', 'Locations.Manage', 'LocationHours.Edit']),
      http.post(api(`/api/v1/gyms/${gymId}/locations`), async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json({ ...centar, id: 'new' }, { status: 201 });
      }),
    );

    await user.click(screen.getByRole('button', { name: 'Add location' }));
    await user.type(screen.getByLabelText('Name'), 'Karpos');
    await user.type(screen.getByLabelText(/^Maximum people inside/), '50');
    await user.click(within(screen.getByRole('heading', { name: 'Add location', level: 2 }).closest('[data-slot="card"]') as HTMLElement).getByRole('button', { name: 'Add location' }));

    await waitFor(() => expect(body).toEqual({ name: 'Karpos', address: null, city: null, timeZone: 'Europe/Skopje', maxCapacity: 50 }));
  });

  it('lets a manager edit hours only at their own location, and sends the whole week with the version as If-Match', async () => {
    let sent: unknown;
    let ifMatch: string | null = null;
    const user = userEvent.setup();
    await open(
      ...gymApi(['Manager'], ['Locations.Read', 'LocationHours.Edit'], [centar.id]),
      http.put(api(`/api/v1/gyms/${gymId}/locations/${centar.id}/hours`), async ({ request }) => {
        ifMatch = request.headers.get('If-Match');
        sent = await request.json();
        return HttpResponse.json(centar);
      }),
    );

    expect(screen.queryByRole('button', { name: 'Add location' })).not.toBeInTheDocument();
    expect(within(card('Aerodrom')).queryByRole('button', { name: /Edit hours/ })).not.toBeInTheDocument();
    await user.click(within(card('Centar')).getByRole('button', { name: 'Edit hours: Centar' }));
    await user.click(screen.getByRole('checkbox', { name: 'Saturday' }));
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() =>
      expect(sent).toEqual({
        days: [
          { dayOfWeek: 'Monday', intervals: [{ opensTimeLocal: '06:00', closesTimeLocal: '23:00' }] },
          {
            dayOfWeek: 'Tuesday',
            intervals: [
              { opensTimeLocal: '07:00', closesTimeLocal: '12:00' },
              { opensTimeLocal: '16:00', closesTimeLocal: '02:00' },
            ],
          },
          { dayOfWeek: 'Saturday', intervals: [{ opensTimeLocal: '07:00', closesTimeLocal: '22:00' }] },
          { dayOfWeek: 'Sunday', intervals: [{ opensTimeLocal: '00:00', closesTimeLocal: '00:00' }] },
        ],
      }),
    );
    expect(ifMatch).toBe('"41"');
  });

  it('adds split hours, a closing time after midnight and a 24-hour day', async () => {
    let sent: { days: { dayOfWeek: string; intervals: unknown[] }[] } | undefined;
    const user = userEvent.setup();
    await open(
      ...gymApi(['Owner'], ['Locations.Read', 'Locations.Manage', 'LocationHours.Edit']),
      http.put(api(`/api/v1/gyms/${gymId}/locations/${centar.id}/hours`), async ({ request }) => {
        sent = (await request.json()) as typeof sent;
        return HttpResponse.json(centar);
      }),
    );

    await user.click(within(card('Centar')).getByRole('button', { name: 'Edit hours: Centar' }));
    // Monday: a second interval in the evening, until 2 at night.
    await user.click(screen.getByRole('button', { name: 'Add hours: Monday' }));
    await user.type(screen.getByLabelText('Monday 2: Opens'), '18:00');
    await user.type(screen.getByLabelText('Monday 2: Closes'), '02:00');
    expect(screen.getAllByText('next day').length).toBeGreaterThan(0);
    // Friday: open around the clock.
    await user.click(screen.getByRole('checkbox', { name: 'Friday' }));
    await user.click(screen.getByRole('checkbox', { name: 'Friday: Open 24 hours' }));
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(sent).toBeDefined());
    expect(sent!.days.find((d) => d.dayOfWeek === 'Monday')!.intervals).toEqual([
      { opensTimeLocal: '06:00', closesTimeLocal: '23:00' },
      { opensTimeLocal: '18:00', closesTimeLocal: '02:00' },
    ]);
    expect(sent!.days.find((d) => d.dayOfWeek === 'Friday')!.intervals).toEqual([{ opensTimeLocal: '00:00', closesTimeLocal: '00:00' }]);
  });

  it('clears an address and the capacity when the owner empties them', async () => {
    let body: unknown;
    const user = userEvent.setup();
    await open(
      ...gymApi(['Owner'], ['Locations.Read', 'Locations.Manage', 'LocationHours.Edit']),
      http.patch(api(`/api/v1/gyms/${gymId}/locations/${centar.id}`), async ({ request }) => {
        body = await request.json();
        return HttpResponse.json(centar);
      }),
    );

    await user.click(within(card('Centar')).getByRole('button', { name: 'Edit: Centar' }));
    await user.clear(screen.getByLabelText(/^Address/));
    await user.clear(screen.getByLabelText(/^Maximum people inside/));
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(body).toMatchObject({ address: '', city: 'Skopje', maxCapacity: 0 }));
  });

  it('shows front desk the locations without any edit buttons', async () => {
    await open(...gymApi(['FrontDesk'], ['Locations.Read', 'CheckIns.Scan'], [centar.id]));

    expect(screen.queryByRole('button', { name: /Edit|Add location|Close location/ })).not.toBeInTheDocument();
    expect(within(card('Centar')).getByText('You can view this, but changes are made by the owner.')).toBeInTheDocument();
  });

  it('tells the owner when the gym is read-only', async () => {
    await open(...gymApi(['Owner'], ['Locations.Read', 'Locations.Manage'], [], true));

    expect(screen.getByRole('status')).toHaveTextContent('This gym is read-only');
  });

  it('never picks a gym where the membership is suspended, even if it was the remembered one', async () => {
    localStorage.setItem('liftarena.currentGym', zenFlow.gymId);
    await open(
      ...gymApi(['Owner'], ['Locations.Read']),
      ...accountApi({ gyms: [{ ...zenFlow, myStatus: 'Suspended' }, ironPeak] }),
    );

    // The locations shown are Iron Peak's (the only gym with an active membership).
    expect(screen.getByRole('heading', { name: /^Centar/ })).toBeInTheDocument();
    expect(screen.queryByRole('combobox')).not.toBeInTheDocument();
  });
});
