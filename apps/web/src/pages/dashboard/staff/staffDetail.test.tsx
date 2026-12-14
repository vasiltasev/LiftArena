import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import type { AvailabilityDto, StaffProfileResponse } from '@liftarena/shared/api';
import { accountApi, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = ironPeak.gymId;
const marko: StaffProfileResponse = {
  gymUserId: 'gu-marko', firstName: 'Marko', lastName: 'Ilievski', photoUrl: null, bio: 'Strength coach.', specialties: ['Strength'], isBookable: true,
  maxSemiPersonalClients: 15, roles: ['Trainer'], locationIds: ['loc-1'],
};
const location = (id: string, name: string, isActive = true) => ({ id, name, address: null, city: null, timeZone: 'Europe/Skopje', maxCapacity: null, isActive, hours: [] });
const service = (id: string, name: string, kind: string, requiresApproval = false) => ({
  id, name, kind, description: null, requiresApproval, durationMinutes: kind === 'Appointment' ? 60 : null, requiresBooking: false, isActive: true,
});

function staffApi(onPut: { profile?: (b: unknown) => void; services?: (b: unknown) => void; availability?: (b: unknown) => HttpResponse<string> | void } = {}, week: AvailabilityDto[] = []) {
  return [
    http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
      HttpResponse.json({ gymId, gymUserId: 'gu-owner', roles: ['Owner'], locationIds: [], permissions: ['Staff.Read', 'Staff.EditProfile', 'Schedule.Read', 'Catalog.Read'], gymReadOnly: false }),
    ),
    http.get(api(`/api/v1/gyms/${gymId}/staff/gu-marko/profile`), () => HttpResponse.json(marko)),
    http.put(api(`/api/v1/gyms/${gymId}/staff/gu-marko/profile`), async ({ request }) => {
      const body = (await request.json()) as Record<string, unknown>;
      onPut.profile?.(body);
      return HttpResponse.json({ ...marko, ...body });
    }),
    http.get(api(`/api/v1/gyms/${gymId}/staff/gu-marko/services`), () => HttpResponse.json([])),
    http.put(api(`/api/v1/gyms/${gymId}/staff/gu-marko/services`), async ({ request }) => {
      onPut.services?.(await request.json());
      return HttpResponse.json([{ serviceId: 's-pt', name: 'Personal training', durationMinutes: 60, requiresApproval: true }]);
    }),
    http.get(api(`/api/v1/gyms/${gymId}/staff/gu-marko/availability`), () => HttpResponse.json(week)),
    http.put(api(`/api/v1/gyms/${gymId}/staff/gu-marko/availability`), async ({ request }) => {
      const body = (await request.json()) as { intervals: AvailabilityDto[] };
      return onPut.availability?.(body) ?? HttpResponse.json(body.intervals);
    }),
    http.get(api(`/api/v1/gyms/${gymId}/services`), () => HttpResponse.json([service('s-pt', 'Personal training', 'Appointment', true), service('s-cls', 'Group classes', 'Class')])),
    http.get(api(`/api/v1/gyms/${gymId}/locations`), () => HttpResponse.json([location('loc-1', 'Centar'), location('loc-2', 'Aerodrom'), location('loc-3', 'Closed', false)])),
    ...accountApi(),
  ];
}

describe('staff detail', () => {
  it('edits the public profile: bio, specialties and bookable', async () => {
    const user = userEvent.setup();
    let saved: unknown = null;
    signedIn();
    server.use(...staffApi({ profile: (b) => (saved = b) }));
    await renderRoute('/dashboard/staff/gu-marko');

    expect(await screen.findByRole('heading', { name: 'Marko Ilievski' })).toBeInTheDocument();
    await user.clear(screen.getByLabelText(/^Bio/));
    await user.type(screen.getByLabelText(/^Bio/), 'Powerlifting and mobility.');
    await user.type(screen.getByLabelText('New specialty, e.g. Strength'), 'Rehab{Enter}');
    await user.type(screen.getByLabelText('New specialty, e.g. Strength'), 'strength{Enter}'); // already there
    await user.click(screen.getByRole('button', { name: 'Remove Strength' }));
    await user.click(screen.getByLabelText(/Members can book this person/));
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(saved).toEqual({ bio: 'Powerlifting and mobility.', specialties: ['Rehab'], isBookable: false }));
  });

  it('offers only appointment services and saves as you tick', async () => {
    const user = userEvent.setup();
    let saved: unknown = null;
    signedIn();
    server.use(...staffApi({ services: (b) => (saved = b) }));
    await renderRoute('/dashboard/staff/gu-marko');

    await user.click(await screen.findByRole('checkbox', { name: /Personal training/ }));
    expect(screen.queryByRole('checkbox', { name: /Group classes/ })).not.toBeInTheDocument();
    await waitFor(() => expect(saved).toEqual({ serviceIds: ['s-pt'] }));
    expect(await screen.findByRole('checkbox', { name: /Personal training/ })).toBeChecked();
  });

  it('edits weekly hours at the person’s locations and says why the API refused them', async () => {
    const user = userEvent.setup();
    let sent: unknown = null;
    let refuse = true;
    signedIn();
    server.use(
      ...staffApi(
        {
          availability: (body) => {
            sent = body;
            if (refuse) {
              refuse = false;
              return HttpResponse.json(
                { code: 'common.validation_failed', status: 400, errors: { intervals: ['scheduling.availability_overlap'] } },
                { status: 400 },
              ) as unknown as HttpResponse<string>;
            }
          },
        },
        [{ locationId: 'loc-1', dayOfWeek: 'Tuesday', startTimeLocal: '16:00', endTimeLocal: '20:00', validFrom: null, validUntil: null }],
      ),
    );
    await renderRoute('/dashboard/staff/gu-marko');

    await user.click(await screen.findByRole('button', { name: 'Add hours' }));
    const [, location] = screen.getAllByLabelText('Location'); // the new row's
    expect(within(location!).queryByText('Aerodrom')).not.toBeInTheDocument(); // only where he works
    expect(within(location!).queryByText('Closed')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Save hours' }));
    expect(await screen.findByText('Some hours overlap. Nobody can be in two places at once.')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Save hours' }));
    await waitFor(() => expect(refuse).toBe(false));
    expect(sent).toEqual({
      intervals: [
        { locationId: 'loc-1', dayOfWeek: 'Monday', startTimeLocal: '09:00', endTimeLocal: '17:00', validFrom: null, validUntil: null },
        { locationId: 'loc-1', dayOfWeek: 'Tuesday', startTimeLocal: '16:00', endTimeLocal: '20:00', validFrom: null, validUntil: null },
      ],
    });
  });
});

describe('provider appointments', () => {
  it('the provider sees their next appointments and answers a request', async () => {
    const user = userEvent.setup();
    let approved = false;
    const startsAt = new Date(Date.now() + 26 * 3_600_000).toISOString();
    const endsAt = new Date(Date.now() + 27 * 3_600_000).toISOString();
    const appointment = (status: string) => ({
      id: 'ap-1', serviceId: 's-pt', serviceName: 'Personal training', locationId: 'loc-1', providerGymUserId: 'gu-marko', memberGymUserId: 'gu-ana',
      otherFirstName: 'Ana', otherLastName: 'Petrovska', startsAt, endsAt, status, notes: 'Knee rehab', respondBy: startsAt, cancellationReason: null, cancelsFreeUntil: startsAt,
    });
    signedIn();
    server.use(
      http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
        HttpResponse.json({ gymId, gymUserId: 'gu-marko', roles: ['Trainer'], locationIds: ['loc-1'], permissions: ['Staff.Read', 'Schedule.Read', 'Catalog.Read', 'Gym.Read'], gymReadOnly: false }),
      ),
      http.get(api(`/api/v1/gyms/${gymId}/appointments`), ({ request }) => {
        expect(new URL(request.url).searchParams.get('providerGymUserId')).toBe('gu-marko');
        return HttpResponse.json([appointment(approved ? 'Confirmed' : 'Requested')]);
      }),
      http.post(api(`/api/v1/gyms/${gymId}/appointments/ap-1/approve`), () => {
        approved = true;
        return HttpResponse.json(appointment('Confirmed'));
      }),
      ...staffApi(),
    );
    await renderRoute('/dashboard/staff/gu-marko');

    expect(await screen.findByText('Ana Petrovska')).toBeInTheDocument();
    expect(screen.getByText('Knee rehab')).toBeInTheDocument();
    expect(screen.getByText('Waiting for an answer')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Approve: Ana Petrovska' }));
    expect(await screen.findByText('Confirmed')).toBeInTheDocument();
    expect(approved).toBe(true);
    expect(screen.queryByRole('button', { name: 'Approve: Ana Petrovska' })).not.toBeInTheDocument();
  });
});
