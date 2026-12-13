import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import type { ServiceResponse, SpaceResponse } from '@liftarena/shared/api';
import { accountApi, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = ironPeak.gymId;
const location = (id: string, name: string) => ({ id, name, address: null, city: null, timeZone: 'Europe/Skopje', maxCapacity: null, isActive: true, hours: [] });
const facility = (id: string, name: string, requiresBooking: boolean): ServiceResponse => ({
  id, name, kind: 'Facility', description: null, requiresApproval: false, durationMinutes: null, requiresBooking, isActive: true,
});
const studio: SpaceResponse = { id: 'sp-1', locationId: 'loc-2', name: 'Studio A', capacity: 16, serviceId: null, serviceName: null, slotMinutes: null, slotCapacity: null, isActive: true };

function spacesApi(me: { roles: string[]; locationIds: string[]; permissions: string[] }, onCreate?: (locationId: string, body: unknown) => void) {
  return [
    http.get(api(`/api/v1/gyms/${gymId}/me`), () => HttpResponse.json({ gymId, gymUserId: 'gu-1', gymReadOnly: false, ...me })),
    http.get(api(`/api/v1/gyms/${gymId}/locations`), () => HttpResponse.json([location('loc-1', 'Centar'), location('loc-2', 'Aerodrom')])),
    http.get(api(`/api/v1/gyms/${gymId}/locations/:locationId/spaces`), ({ params }) => HttpResponse.json(params.locationId === 'loc-2' ? [studio] : [])),
    http.get(api(`/api/v1/gyms/${gymId}/services`), () => HttpResponse.json([facility('s-sauna', 'Sauna', true), facility('s-sol', 'Solarium', false)])),
    http.post(api(`/api/v1/gyms/${gymId}/locations/:locationId/spaces`), async ({ params, request }) => {
      onCreate?.(params.locationId as string, await request.json());
      return HttpResponse.json(studio, { status: 201 });
    }),
    ...accountApi(),
  ];
}

describe('settings: spaces', () => {
  it('adds a sauna booked in slots, asking for slot settings only for slot facilities', async () => {
    const user = userEvent.setup();
    let created: { locationId: string; body: unknown } | null = null;
    signedIn();
    server.use(...spacesApi({ roles: ['Owner'], locationIds: [], permissions: ['Schedule.Read', 'Schedule.Manage', 'Catalog.Read'] }, (locationId, body) => (created = { locationId, body })));
    await renderRoute('/dashboard/settings/spaces');

    await user.click(await screen.findByRole('button', { name: 'Add space' }));
    await user.type(screen.getByLabelText('Name'), 'Sauna');
    await user.type(screen.getByLabelText(/^People/), '6');
    await user.selectOptions(screen.getByLabelText('Used for'), 's-sol');
    expect(screen.getByText('Walk-in: members just come and scan at the door.')).toBeInTheDocument();
    expect(screen.queryByLabelText('People per slot')).not.toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText('Used for'), 's-sauna');
    await user.type(screen.getByLabelText('People per slot'), '8');
    await user.click(screen.getByRole('button', { name: 'Add space' }));
    expect(await screen.findByText("People per slot: at least 1 and at most the space's capacity.")).toBeInTheDocument();
    expect(created).toBeNull();

    await user.clear(screen.getByLabelText('People per slot'));
    await user.type(screen.getByLabelText('People per slot'), '6');
    await user.click(screen.getByRole('button', { name: 'Add space' }));
    await waitFor(() => expect(created).toEqual({ locationId: 'loc-1', body: { name: 'Sauna', capacity: 6, serviceId: 's-sauna', slotMinutes: 45, slotCapacity: 6 } }));
  });

  it('lets a manager change spaces only at their own location', async () => {
    const user = userEvent.setup();
    signedIn();
    server.use(...spacesApi({ roles: ['Manager'], locationIds: ['loc-2'], permissions: ['Schedule.Read', 'Schedule.Manage', 'Catalog.Read'] }));
    await renderRoute('/dashboard/settings/spaces');

    expect(await screen.findByText('Studio A')).toBeInTheDocument(); // opens at their own location
    expect(screen.getByLabelText('Location')).toHaveValue('loc-2');
    expect(screen.getByRole('button', { name: 'Add space' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Edit: Studio A' })).toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText('Location'), 'loc-1');
    expect(await screen.findByText('Only owners and managers change spaces.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Add space' })).not.toBeInTheDocument();
  });
});
