import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import type { PlanResponse, ServiceResponse } from '@liftarena/shared/api';
import { accountApi, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = ironPeak.gymId;
const service = (id: string, name: string, kind: ServiceResponse['kind']): ServiceResponse => ({
  id, name, kind, description: null, requiresApproval: false, durationMinutes: kind === 'Appointment' ? 60 : null, requiresBooking: false, isActive: true,
});
const access = service('s-1', 'Gym access', 'Access');
const sauna = service('s-2', 'Sauna', 'Facility');
const mkd = (denars: number) => ({ amount: denars * 100, currency: 'MKD' });
const monthly: PlanResponse = {
  id: 'p-1', name: 'Monthly', description: null, price: mkd(1800), billingType: 'Recurring', interval: 'Month', validityDays: null,
  locationAccess: 'AllLocations', locationIds: [], minimumCommitmentMonths: 0, maxFreezeDaysPerYear: 30, joiningFee: mkd(0),
  entitlements: [{ serviceId: 's-1', serviceName: 'Gym access', serviceKind: 'Access', allowanceType: 'Unlimited', quantity: null, period: null }], isActive: true, version: 12,
};

function catalogApi({ permissions = ['Gym.Read', 'Catalog.Read', 'Catalog.Manage', 'Locations.Read'], plans = [monthly], services = [access, sauna] } = {}) {
  return [
    http.get(api(`/api/v1/gyms/${gymId}/me`), () => HttpResponse.json({ gymId, gymUserId: 'gu-1', roles: ['Owner'], locationIds: [], permissions, gymReadOnly: false })),
    http.get(api(`/api/v1/gyms/${gymId}/plans`), () => HttpResponse.json(plans)),
    http.get(api(`/api/v1/gyms/${gymId}/services`), () => HttpResponse.json(services)),
    http.get(api(`/api/v1/gyms/${gymId}/locations`), () => HttpResponse.json([])),
    http.get(api(`/api/v1/gyms/${gymId}`), () =>
      HttpResponse.json({ id: gymId, slug: 'iron-peak', name: 'Iron Peak', tagline: null, defaultTimeZone: 'Europe/Skopje', currency: 'MKD', defaultLanguage: 'mk', status: 'Active', trialEndsAt: null }),
    ),
  ];
}

describe('catalog', () => {
  it('shows each offer with its price and what’s included', async () => {
    signedIn();
    server.use(...catalogApi(), ...accountApi());
    await renderRoute('/dashboard/catalog');

    const card = (await screen.findByText('Monthly')).closest('li')!;
    expect(within(card).getByText(/1,800\.00 per month/)).toBeInTheDocument();
    expect(within(card).getByText('Gym access')).toBeInTheDocument();
    expect(within(card).getByText('Unlimited')).toBeInTheDocument();
  });

  it('builds an offer from services with limits; prices are typed in whole denars', async () => {
    const user = userEvent.setup();
    let body: Record<string, unknown> = {};
    signedIn();
    server.use(
      http.post(api(`/api/v1/gyms/${gymId}/plans`), async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json(monthly, { status: 201 });
      }),
      ...catalogApi(),
      ...accountApi(),
    );
    await renderRoute('/dashboard/catalog');

    await user.click(await screen.findByRole('button', { name: 'Add offer' }));
    await user.click(screen.getAllByRole('button', { name: 'Add offer' }).at(-1)!); // submit empty: errors shown
    expect(screen.getByText('Add at least one service.')).toBeInTheDocument();

    await user.type(screen.getByRole('textbox', { name: 'Name' }), 'Premium');
    await user.type(screen.getByRole('textbox', { name: 'Price (MKD)' }), '2500');
    await user.selectOptions(screen.getByRole('combobox', { name: 'Add a service' }), 'Gym access');
    await user.selectOptions(screen.getByRole('combobox', { name: 'Add a service' }), 'Sauna');
    const limits = screen.getAllByRole('combobox', { name: 'Limit' });
    await user.selectOptions(limits[1]!, 'PerPeriod');
    await user.clear(screen.getByRole('textbox', { name: 'Times' }));
    await user.type(screen.getByRole('textbox', { name: 'Times' }), '4');
    await user.click(screen.getAllByRole('button', { name: 'Add offer' }).at(-1)!);

    await waitFor(() =>
      expect(body).toMatchObject({
        name: 'Premium', price: { amount: 250000, currency: 'MKD' }, billingType: 'Recurring', interval: 'Month', locationAccess: 'AllLocations',
        entitlements: [
          { serviceId: 's-1', allowanceType: 'Unlimited', quantity: null, period: null },
          { serviceId: 's-2', allowanceType: 'PerPeriod', quantity: 4, period: 'Month' },
        ],
      }),
    );
  });

  it('saves an edited offer with its version as If-Match', async () => {
    const user = userEvent.setup();
    let ifMatch: string | null = null;
    signedIn();
    server.use(
      http.put(api(`/api/v1/gyms/${gymId}/plans/p-1`), ({ request }) => {
        ifMatch = request.headers.get('If-Match');
        return HttpResponse.json({ ...monthly, version: 13 });
      }),
      ...catalogApi(),
      ...accountApi(),
    );
    await renderRoute('/dashboard/catalog');

    await user.click(await screen.findByRole('button', { name: 'Edit: Monthly' }));
    expect(screen.getByText(/keep the price they paid/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(ifMatch).toBe('"12"'));
  });

  it('front desk sees the catalog but can’t change it', async () => {
    signedIn();
    server.use(...catalogApi({ permissions: ['Gym.Read', 'Catalog.Read'] }), ...accountApi());
    await renderRoute('/dashboard/catalog');

    expect(await screen.findByText('Monthly')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Add offer' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Edit:/ })).not.toBeInTheDocument();
  });

  it('services show only the settings of their kind, and the kind is fixed once created', async () => {
    const user = userEvent.setup();
    let created: Record<string, unknown> = {};
    signedIn();
    server.use(
      http.post(api(`/api/v1/gyms/${gymId}/services`), async ({ request }) => {
        created = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json(service('s-3', 'Massage', 'Appointment'), { status: 201 });
      }),
      ...catalogApi(),
      ...accountApi(),
    );
    await renderRoute('/dashboard/catalog?tab=services');

    await user.click(await screen.findByRole('button', { name: 'Add service' }));
    expect(screen.queryByRole('textbox', { name: 'Length (minutes)' })).not.toBeInTheDocument();
    await user.selectOptions(screen.getByRole('combobox', { name: 'Kind' }), 'Appointment');
    expect(screen.getByRole('textbox', { name: 'Length (minutes)' })).toHaveValue('60');
    await user.type(screen.getByRole('textbox', { name: 'Name' }), 'Massage');
    await user.click(screen.getByRole('checkbox', { name: /confirms each request/ })); // on by default: turn off
    await user.click(screen.getAllByRole('button', { name: 'Add service' }).at(-1)!);
    await waitFor(() => expect(created).toMatchObject({ name: 'Massage', kind: 'Appointment', durationMinutes: 60, requiresApproval: false }));

    await user.click(screen.getByRole('button', { name: 'Edit: Sauna' }));
    expect(screen.getByRole('combobox', { name: 'Kind' })).toBeDisabled();
  });
});

describe('wizard catalog step', () => {
  it('applies the typical-gym template with one click, then shows the offers', async () => {
    const user = userEvent.setup();
    let applied = false;
    signedIn();
    server.use(
      http.post(api(`/api/v1/gyms/${gymId}/catalog/starter-template`), () => {
        applied = true;
        return HttpResponse.json({ services: [access], plans: [monthly] });
      }),
      http.get(api(`/api/v1/gyms/${gymId}/services`), () => HttpResponse.json(applied ? [access] : [])),
      http.get(api(`/api/v1/gyms/${gymId}/plans`), () => HttpResponse.json(applied ? [monthly] : [])),
      http.get(api(`/api/v1/gyms/${gymId}/onboarding`), () => HttpResponse.json({ steps: [{ key: 'catalog', status: applied ? 'Done' : 'Todo' }], completed: false })),
      ...catalogApi({ permissions: ['Gym.Read', 'Catalog.Read', 'Catalog.Manage', 'Onboarding.Read', 'Locations.Read'] }),
      ...accountApi(),
    );
    await renderRoute(`/setup/${gymId}/catalog`);

    expect(await screen.findByText('Monthly: 1,800 MKD')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Use this template' }));

    expect(await screen.findByRole('button', { name: 'Edit: Monthly' })).toBeInTheDocument();
    expect(applied).toBe(true);
  });
});

describe('promo codes', () => {
  it('creates a code for chosen offers (amount in whole denars) and switches one off', async () => {
    const user = userEvent.setup();
    let body: Record<string, unknown> = {};
    let active = true;
    const existing = { id: 'pc-1', code: 'WELCOME', percentOff: 10, amountOff: null, duration: 'Repeating', durationMonths: 3, maxRedemptions: 50, expiresAt: null, planIds: ['p-1'], timesUsed: 7 };
    signedIn();
    server.use(
      http.get(api(`/api/v1/gyms/${gymId}/promo-codes`), () => HttpResponse.json([{ ...existing, isActive: active }])),
      http.post(api(`/api/v1/gyms/${gymId}/promo-codes`), async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json({ ...existing, id: 'pc-2', code: 'SPRING', isActive: true }, { status: 201 });
      }),
      http.patch(api(`/api/v1/gyms/${gymId}/promo-codes/pc-1`), async ({ request }) => {
        active = ((await request.json()) as { isActive: boolean }).isActive;
        return HttpResponse.json({ ...existing, isActive: active });
      }),
      ...catalogApi(),
      ...accountApi(),
    );
    await renderRoute('/dashboard/catalog?tab=promos');

    expect(await screen.findByText('WELCOME')).toBeInTheDocument();
    expect(screen.getByText(/10 % off for 3 months · Monthly/)).toBeInTheDocument();
    expect(screen.getByText('Used 7 of 50')).toBeInTheDocument();

    await user.type(screen.getByRole('textbox', { name: 'Code' }), 'spring');
    await user.selectOptions(screen.getByRole('combobox', { name: 'Percent or amount' }), 'MKD');
    await user.type(screen.getByRole('textbox', { name: 'Discount value' }), '300');
    await user.click(screen.getByRole('checkbox', { name: 'Monthly' }));
    await user.click(screen.getByRole('button', { name: 'Create code' }));
    await waitFor(() =>
      expect(body).toMatchObject({ code: 'spring', percentOff: null, amountOff: { amount: 30000, currency: 'MKD' }, duration: 'Once', planIds: ['p-1'] }),
    );

    await user.click(screen.getByRole('button', { name: 'Switch off WELCOME' }));
    expect(await screen.findByText('Switched off')).toBeInTheDocument();
  });
});
