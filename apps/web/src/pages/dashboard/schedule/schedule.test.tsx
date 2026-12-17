import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import type { ClassScheduleResponse, ClassSessionResponse } from '@liftarena/shared/api';
import { accountApi, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';
import { place } from './placement';
import { addDays, clock, mondayOf, todayIn, zonedParts } from './time';

const gymId = ironPeak.gymId;
const zone = 'Europe/Skopje';
const monday = mondayOf(todayIn(zone));
const location = { id: 'loc-1', name: 'Centar', address: null, city: null, timeZone: zone, maxCapacity: null, isActive: true, hours: [] };
const space = (id: string, name: string) => ({ id, locationId: 'loc-1', name, capacity: 12, serviceId: null, serviceName: null, slotMinutes: null, slotCapacity: null, isActive: true });
const spin = { id: 'ct-spin', name: 'Spin', description: null, serviceId: 's-1', serviceName: 'Group classes', color: '#3B82F6', imageUrl: null, defaultDurationMinutes: 45, defaultCapacity: 12, defaultMinParticipants: 5, isActive: true };
const marko = { gymUserId: 'gu-marko', userId: 'u-m', firstName: 'Marko', lastName: 'Ilievski', email: 'm@x.mk', status: 'Active', roles: ['Trainer'], locationIds: ['loc-1'], maxSemiPersonalClients: 15 };
const elena = { ...marko, gymUserId: 'gu-elena', firstName: 'Elena', lastName: 'Stojanova' };
const session = (over: Partial<ClassSessionResponse> = {}): ClassSessionResponse => ({
  id: 'cs-1', classTypeId: 'ct-spin', locationId: 'loc-1', spaceId: 'sp-a', scheduleId: 'sch-1', trainerGymUserId: 'gu-marko',
  startsAt: `${addDays(monday, 2)}T17:00:00Z`, endsAt: `${addDays(monday, 2)}T17:45:00Z`, capacity: 12, bookedCount: 3, minParticipants: 5,
  status: 'Scheduled', cancellationReason: null, isEdited: false, runAnyway: false, minCheckedAt: null, ...over,
});
const schedule: ClassScheduleResponse = {
  id: 'sch-1', classTypeId: 'ct-spin', locationId: 'loc-1', spaceId: 'sp-a', trainerGymUserId: 'gu-marko', daysOfWeek: ['Monday', 'Wednesday'],
  startTimeLocal: '18:00', durationMinutes: 45, capacity: 12, minParticipants: 5, validFrom: monday, validUntil: null, isActive: true, version: 77,
};

function scheduleApi(extra: Parameters<typeof server.use> = [], sessions: ClassSessionResponse[] = [session()]) {
  return [
    ...extra,
    http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
      HttpResponse.json({ gymId, gymUserId: 'gu-owner', roles: ['Owner'], locationIds: [], gymReadOnly: false, permissions: ['Schedule.Read', 'Schedule.Manage', 'Staff.Read', 'Catalog.Read', 'Bookings.Manage'] }),
    ),
    http.get(api(`/api/v1/gyms/${gymId}/locations`), () => HttpResponse.json([location])),
    http.get(api(`/api/v1/gyms/${gymId}/locations/loc-1/spaces`), () => HttpResponse.json([space('sp-a', 'Studio A'), space('sp-b', 'Studio B')])),
    http.get(api(`/api/v1/gyms/${gymId}/class-types`), () => HttpResponse.json([spin])),
    http.get(api(`/api/v1/gyms/${gymId}/staff`), () => HttpResponse.json([marko, elena])),
    http.get(api(`/api/v1/gyms/${gymId}/class-sessions`), () => HttpResponse.json(sessions)),
    http.get(api(`/api/v1/gyms/${gymId}/class-sessions/cs-1`), () => HttpResponse.json(sessions[0])),
    http.get(api(`/api/v1/gyms/${gymId}/class-schedules`), () => HttpResponse.json([schedule])),
    http.get(api(`/api/v1/gyms/${gymId}/class-sessions/cs-1/bookings`), () => HttpResponse.json([])),
    ...accountApi(),
  ];
}

describe('placing sessions in a week', () => {
  it('uses the local day and time, and puts overlapping classes side by side', () => {
    const placed = place(
      [session(), session({ id: 'cs-2', spaceId: 'sp-b', startsAt: `${addDays(monday, 2)}T17:30:00Z`, endsAt: `${addDays(monday, 2)}T18:15:00Z` })],
      monday,
      zone,
    );
    expect(placed.map((p) => [p.day, p.start, p.lane, p.lanes])).toEqual([[2, 18 * 60, 0, 2], [2, 18 * 60 + 30, 1, 2]]);
  });
});

describe('schedule', () => {
  it('shows the week’s classes at the location’s time, and those below their minimum', async () => {
    signedIn();
    server.use(...scheduleApi([], [session(), session({ id: 'cs-2', startsAt: `${addDays(monday, 4)}T08:00:00Z`, endsAt: `${addDays(monday, 4)}T09:00:00Z`, status: 'Cancelled', minParticipants: null })]));
    await renderRoute('/dashboard/schedule');

    const link = (await screen.findAllByRole('link', { name: /Spin/ }))[0]!;
    expect(link).toHaveAttribute('href', '/dashboard/schedule/sessions/cs-1');
    expect(within(link).getByText(/18:00 · 3\/12 · Marko Ilievski/)).toBeInTheDocument(); // 17:00 UTC = 18:00 in Skopje
    expect(within(link).getByText('needs 2 more')).toBeInTheDocument();
    const local = clock(zonedParts(`${addDays(monday, 4)}T08:00:00Z`, zone).minutes); // 09:00 in winter, 10:00 in summer
    expect(screen.getByText(new RegExp(`${local} · cancelled`))).toBeInTheDocument();
  });

  it('creates a schedule with the class type’s defaults and says when it clashes', async () => {
    const user = userEvent.setup();
    let body: unknown = null;
    let first = true;
    signedIn();
    server.use(
      ...scheduleApi([
        http.post(api(`/api/v1/gyms/${gymId}/class-schedules`), async ({ request }) => {
          body = await request.json();
          if (first) {
            first = false;
            return HttpResponse.json({ code: 'scheduling.space_taken', status: 409, at: `${addDays(monday, 7)}T17:00:00Z` }, { status: 409 });
          }
          return HttpResponse.json(schedule, { status: 201 });
        }),
      ]),
    );
    await renderRoute('/dashboard/schedule?tab=schedules');

    await user.click(await screen.findByRole('button', { name: 'New schedule' }));
    expect(screen.getByLabelText('Length (minutes)')).toHaveValue('45');
    expect(screen.getByLabelText(/^Minimum to run/)).toHaveValue('5');
    await user.click(screen.getByRole('checkbox', { name: 'Friday' }));
    await user.click(screen.getByRole('checkbox', { name: 'Monday' }));
    await user.click(screen.getByRole('button', { name: 'New schedule' }));

    expect(await screen.findByText('Another class uses this space at that time.')).toBeInTheDocument();
    expect(screen.getByText(/Clash: .*18:00/)).toBeInTheDocument();
    expect(body).toMatchObject({ classTypeId: 'ct-spin', spaceId: 'sp-a', trainerGymUserId: 'gu-marko', daysOfWeek: ['Monday', 'Friday'], durationMinutes: 45, capacity: 12, minParticipants: 5, validUntil: null });

    await user.click(screen.getByRole('button', { name: 'New schedule' }));
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Cancel' })).not.toBeInTheDocument()); // form closed after saving
  });

  it('edits a schedule with the version it read', async () => {
    const user = userEvent.setup();
    let ifMatch: string | null = null;
    signedIn();
    server.use(
      ...scheduleApi([
        http.put(api(`/api/v1/gyms/${gymId}/class-schedules/sch-1`), ({ request }) => {
          ifMatch = request.headers.get('If-Match');
          return HttpResponse.json(schedule);
        }),
      ]),
    );
    await renderRoute('/dashboard/schedule?tab=schedules');

    expect(await screen.findByText('Mon, Wed · 45 minutes · Studio A · Marko Ilievski')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: /Edit: Spin 18:00/ }));
    await user.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(ifMatch).toBe('"77"'));
  });

  it('changes one class only: a substitute trainer, then cancels it with a reason', async () => {
    const user = userEvent.setup();
    const sent: Record<string, unknown> = {};
    // Tomorrow, whatever day the test runs: a class that's over can't be changed (the page hides the form).
    const when = { startsAt: new Date(Date.now() + 26 * 3_600_000).toISOString(), endsAt: new Date(Date.now() + 27 * 3_600_000).toISOString() };
    signedIn();
    server.use(
      ...scheduleApi(
        [
          http.put(api(`/api/v1/gyms/${gymId}/class-sessions/cs-1`), async ({ request }) => {
            sent.edit = await request.json();
            return HttpResponse.json(session({ ...when, trainerGymUserId: 'gu-elena', capacity: 10, isEdited: true }));
          }),
          http.post(api(`/api/v1/gyms/${gymId}/class-sessions/cs-1/cancel`), async ({ request }) => {
            sent.cancel = await request.json();
            return HttpResponse.json(session({ ...when, status: 'Cancelled', cancellationReason: 'Trainer ill' }));
          }),
        ],
        [session(when)],
      ),
    );
    await renderRoute('/dashboard/schedule/sessions/cs-1');

    expect(await screen.findByRole('heading', { name: 'Spin' })).toBeInTheDocument();
    await user.selectOptions(await screen.findByLabelText('Trainer'), 'gu-elena');
    await user.clear(screen.getByLabelText('Spots'));
    await user.type(screen.getByLabelText('Spots'), '10');
    await user.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByText('Changed by hand')).toBeInTheDocument();
    expect(sent.edit).toEqual({ trainerGymUserId: 'gu-elena', capacity: 10, minParticipants: 5 });

    await user.click(screen.getByRole('button', { name: 'Cancel this class' }));
    await user.type(screen.getByLabelText(/Reason \(members will see it\)/), 'Trainer ill');
    await user.click(screen.getByRole('button', { name: 'Cancel the class' }));
    expect(await screen.findByText('Reason: Trainer ill')).toBeInTheDocument();
    expect(sent.cancel).toEqual({ reason: 'Trainer ill' });
    expect(screen.queryByRole('button', { name: 'Cancel this class' })).not.toBeInTheDocument(); // cancelled: nothing to change
  });
});

describe('class roster', () => {
  it('marks who came once the class is about to start', async () => {
    const user = userEvent.setup();
    let marked: unknown = null;
    const started = new Date(Date.now() - 10 * 60_000).toISOString();
    const ended = new Date(Date.now() + 35 * 60_000).toISOString();
    signedIn();
    server.use(
      ...scheduleApi(
        [
          http.get(api(`/api/v1/gyms/${gymId}/class-sessions/cs-1/bookings`), () =>
            HttpResponse.json([
              { bookingId: 'b-1', gymUserId: 'gu-1', firstName: 'Ana', lastName: 'Petrovska', status: marked ? 'NoShow' : 'Booked', bookedAt: started },
              { bookingId: 'b-2', gymUserId: 'gu-2', firstName: 'Bojan', lastName: 'Trajkovski', status: 'Attended', bookedAt: started },
              { bookingId: 'b-3', gymUserId: 'gu-3', firstName: 'Sara', lastName: 'Nikolova', status: 'Cancelled', bookedAt: started },
            ]),
          ),
          http.post(api(`/api/v1/gyms/${gymId}/bookings/b-1/attendance`), async ({ request }) => {
            marked = await request.json();
            return HttpResponse.json({ id: 'b-1', classSessionId: 'cs-1', status: 'NoShow', bookedAt: started, cancelledAt: null, memberPlanId: 'mp-1' });
          }),
        ],
        [session({ startsAt: started, endsAt: ended })],
      ),
    );
    await renderRoute('/dashboard/schedule/sessions/cs-1');

    expect(await screen.findByRole('heading', { name: '2 booked' })).toBeInTheDocument(); // cancelled ones aren't counted
    expect(screen.getByRole('button', { name: 'Came: Bojan Trajkovski' })).toBeDisabled();
    await user.click(screen.getByRole('button', { name: 'No-show: Ana Petrovska' }));
    await waitFor(() => expect(marked).toEqual({ attended: false }));
    expect(await screen.findAllByText('No-show')).not.toHaveLength(0);
  });
});

describe('minimum group size', () => {
  const soon = new Date(Date.now() + 26 * 3_600_000).toISOString();
  const soonEnd = new Date(Date.now() + 27 * 3_600_000).toISOString();

  it('shows how many are missing and lets a manager run the class anyway', async () => {
    const user = userEvent.setup();
    let ran = false;
    signedIn();
    server.use(
      ...scheduleApi(
        [
          http.post(api(`/api/v1/gyms/${gymId}/class-sessions/cs-1/run-anyway`), () => {
            ran = true;
            return HttpResponse.json(session({ minParticipants: 4, bookedCount: 1, runAnyway: true, startsAt: soon, endsAt: soonEnd }));
          }),
        ],
        [session({ minParticipants: 4, bookedCount: 1, startsAt: soon, endsAt: soonEnd })],
      ),
    );
    await renderRoute('/dashboard/schedule/sessions/cs-1');

    expect(await screen.findByText(/Needs 3 more bookings to reach the minimum/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Run anyway' }));
    await waitFor(() => expect(ran).toBe(true));
    expect(await screen.findByText('Runs even if fewer than the minimum book.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Run anyway' })).not.toBeInTheDocument();
  });

  it('explains a class the minimum check cancelled', async () => {
    signedIn();
    server.use(...scheduleApi([], [session({ minParticipants: 4, status: 'Cancelled', cancellationReason: 'MinimumNotReached' })]));
    await renderRoute('/dashboard/schedule/sessions/cs-1');

    expect(await screen.findByText(/Cancelled automatically: fewer people booked than the minimum/)).toBeInTheDocument();
  });
});

describe('facilities tab', () => {
  it('shows who booked the sauna on a day and lets the desk cancel', async () => {
    const user = userEvent.setup();
    let cancelled = false;
    const startsAt = new Date(Date.now() + 30 * 3_600_000).toISOString();
    const endsAt = new Date(Date.now() + 31 * 3_600_000).toISOString();
    const booking = { id: 'fb-1', spaceId: 'sp-sauna', spaceName: 'Sauna', locationId: 'loc-1', gymUserId: 'gu-ana', firstName: 'Ana', lastName: 'Petrovska', startsAt, endsAt, cancelsFreeUntil: startsAt };
    signedIn();
    server.use(
      ...scheduleApi([
        http.get(api(`/api/v1/gyms/${gymId}/facilities`), () =>
          HttpResponse.json([
            { spaceId: 'sp-sauna', name: 'Sauna', locationId: 'loc-1', serviceId: 's-sauna', serviceName: 'Sauna', requiresBooking: true, slotMinutes: 60, slotCapacity: 4 },
            { spaceId: 'sp-sol', name: 'Solarium', locationId: 'loc-1', serviceId: 's-sol', serviceName: 'Solarium', requiresBooking: false, slotMinutes: null, slotCapacity: null },
          ]),
        ),
        http.get(api(`/api/v1/gyms/${gymId}/facility-bookings`), () => HttpResponse.json([{ ...booking, status: cancelled ? 'Cancelled' : 'Booked' }])),
        http.post(api(`/api/v1/gyms/${gymId}/facility-bookings/fb-1/cancel`), () => {
          cancelled = true;
          return HttpResponse.json({ ...booking, status: 'Cancelled' });
        }),
      ]),
    );
    await renderRoute('/dashboard/schedule?tab=facilities');

    expect(await screen.findByRole('heading', { name: 'Sauna' })).toBeInTheDocument();
    expect(screen.getByText('60-minute slots, 4 per slot')).toBeInTheDocument();
    expect(screen.getByText(/Walk-in, no bookings: Solarium/)).toBeInTheDocument();
    expect(await screen.findByText('Ana Petrovska')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Cancel: Ana Petrovska' }));
    await waitFor(() => expect(cancelled).toBe(true));
    expect(await screen.findByText('Cancelled')).toBeInTheDocument();
  });
});
