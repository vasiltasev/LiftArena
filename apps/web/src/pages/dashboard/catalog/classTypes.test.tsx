import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import type { ClassTypeResponse, ServiceResponse } from '@liftarena/shared/api';
import { accountApi, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = ironPeak.gymId;
const service = (id: string, name: string, kind: ServiceResponse['kind']): ServiceResponse => ({
  id, name, kind, description: null, requiresApproval: false, durationMinutes: null, requiresBooking: false, isActive: true,
});
const spin: ClassTypeResponse = {
  id: 'ct-1', name: 'Spin', description: null, serviceId: 's-class', serviceName: 'Group classes', color: '#3B82F6', imageUrl: null,
  defaultDurationMinutes: 45, defaultCapacity: 12, defaultMinParticipants: 5, isActive: true,
};

function classTypesApi({ permissions = ['Catalog.Read', 'Catalog.Manage', 'Schedule.Read', 'Schedule.Manage'], services = [service('s-class', 'Group classes', 'Class'), service('s-acc', 'Gym access', 'Access')], onCreate = undefined as ((body: unknown) => void) | undefined } = {}) {
  return [
    http.get(api(`/api/v1/gyms/${gymId}/me`), () => HttpResponse.json({ gymId, gymUserId: 'gu-1', roles: ['Owner'], locationIds: [], permissions, gymReadOnly: false })),
    http.get(api(`/api/v1/gyms/${gymId}/class-types`), () => HttpResponse.json([spin])),
    http.get(api(`/api/v1/gyms/${gymId}/services`), () => HttpResponse.json(services)),
    http.post(api(`/api/v1/gyms/${gymId}/class-types`), async ({ request }) => {
      onCreate?.(await request.json());
      return HttpResponse.json(spin, { status: 201 });
    }),
    ...accountApi(),
  ];
}

describe('catalog: class types', () => {
  it('shows each class type with its defaults and service', async () => {
    signedIn();
    server.use(...classTypesApi());
    await renderRoute('/dashboard/catalog?tab=classTypes');

    const card = (await screen.findByText('Spin')).closest('li')!;
    expect(within(card).getByText('45 min · 12 spots · at least 5')).toBeInTheDocument();
    expect(within(card).getByText('Uses the allowance of: Group classes')).toBeInTheDocument();
  });

  it('adds a class type with a colour, checking the minimum against the spots', async () => {
    const user = userEvent.setup();
    let body: unknown = null;
    signedIn();
    server.use(...classTypesApi({ onCreate: (b) => (body = b) }));
    await renderRoute('/dashboard/catalog?tab=classTypes');

    await user.click(await screen.findByRole('button', { name: 'Add class type' }));
    await user.type(screen.getByLabelText('Name'), 'Pilates');
    expect(screen.getByLabelText('Uses the allowance of')).toHaveValue('s-class');
    expect(within(screen.getByLabelText('Uses the allowance of')).queryByText('Gym access')).not.toBeInTheDocument(); // Class services only
    await user.click(screen.getByRole('radio', { name: 'Violet' }));
    await user.clear(screen.getByLabelText('Spots'));
    await user.type(screen.getByLabelText('Spots'), '10');
    await user.type(screen.getByLabelText(/^Minimum to run/), '11');
    await user.click(screen.getByRole('button', { name: 'Add class type' }));
    expect(await screen.findByText('The minimum must be between 1 and the number of spots.')).toBeInTheDocument();
    expect(body).toBeNull();

    await user.clear(screen.getByLabelText(/^Minimum to run/));
    await user.type(screen.getByLabelText(/^Minimum to run/), '4');
    await user.click(screen.getByRole('button', { name: 'Add class type' }));
    await waitFor(() =>
      expect(body).toEqual({
        name: 'Pilates', serviceId: 's-class', color: '#8B5CF6', defaultDurationMinutes: 60, defaultCapacity: 10, defaultMinParticipants: 4, description: null,
      }),
    );
  });

  it('asks for a Class service before a class type can be added', async () => {
    signedIn();
    server.use(...classTypesApi({ services: [service('s-acc', 'Gym access', 'Access')] }));
    await renderRoute('/dashboard/catalog?tab=classTypes');
    expect(await screen.findByText('Add a service of the kind Group class first (Services tab).')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Add class type' })).not.toBeInTheDocument();
  });

  it('is read-only for staff without Schedule.Manage', async () => {
    signedIn();
    server.use(...classTypesApi({ permissions: ['Catalog.Read', 'Schedule.Read'] }));
    await renderRoute('/dashboard/catalog?tab=classTypes');
    expect(await screen.findByText('Spin')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Edit: Spin/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Add class type' })).not.toBeInTheDocument();
  });
});
