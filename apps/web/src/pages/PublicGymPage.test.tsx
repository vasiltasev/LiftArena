import { screen, waitFor, within } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { api, server } from '@/test/server';
import { renderRoute } from '@/test/render';

const gymUrl = api('/api/v1/public/gyms/:slug');
const offersUrl = api('/api/v1/public/gyms/:slug/offers');

function publicGym(over: Record<string, unknown> = {}) {
  return {
    id: '0190a000-0000-7000-8000-000000000001', slug: 'iron-peak', name: 'Iron Peak', tagline: 'Lift heavy.', status: 'Active',
    branding: { primaryColor: '#B91C1C', secondaryColor: '#1F2937', accentColor: '#F59E0B', fontFamily: 'Montserrat', logoUrl: null, heroImageUrl: null, version: 3 },
    locations: [
      {
        id: 'loc-1', name: 'Centar', address: 'Partizanska 1', city: 'Skopje', timeZone: 'Europe/Skopje',
        hours: [{ dayOfWeek: 'Monday', intervals: [{ opensTimeLocal: '06:00', closesTimeLocal: '23:00' }] }],
      },
    ],
    ...over,
  };
}

const monthly = {
  id: 'p-1', name: 'Monthly', description: null, price: { amount: 180000, currency: 'MKD' }, billingType: 'Recurring', interval: 'Month', validityDays: null,
  locationAccess: 'AllLocations', locationIds: [], minimumCommitmentMonths: 0, joiningFee: { amount: 0, currency: 'MKD' },
  entitlements: [{ serviceId: 's-1', serviceName: 'Gym access', serviceKind: 'Access', allowanceType: 'Unlimited', quantity: null, period: null }],
};

describe('public gym page', () => {
  it('shows the gym, its offers, its location with hours, and opens the app', async () => {
    server.use(
      http.get(offersUrl, () => HttpResponse.json([monthly])),
      http.get(gymUrl, () => HttpResponse.json(publicGym())),
    );

    await renderRoute('/g/iron-peak');

    expect(await screen.findByRole('heading', { name: 'Iron Peak' })).toBeInTheDocument();
    expect(screen.getByText('Lift heavy.')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Open in the app' })).toHaveAttribute('href', 'liftarena://g/iron-peak');

    const offer = (await screen.findByRole('heading', { name: 'Monthly' })).closest('li')!;
    expect(within(offer).getByText('MKD 1,800.00')).toBeInTheDocument();
    expect(within(offer).getByText('Unlimited')).toBeInTheDocument();

    expect(screen.getByText('Partizanska 1, Skopje')).toBeInTheDocument();
    expect(screen.getByText('06:00–23:00')).toBeInTheDocument();
    // The page wears the gym's brand.
    await waitFor(() => expect(document.documentElement.style.getPropertyValue('--brand-primary').toUpperCase()).toBe('#B91C1C'));
  });

  it('translates the API error code instead of showing the server text', async () => {
    server.use(
      http.get(gymUrl, () =>
        HttpResponse.json(
          { status: 404, code: 'tenancy.gym_not_found', detail: 'Gym not found (server English)', traceId: '00-abc-01' },
          { status: 404 },
        ),
      ),
    );

    await renderRoute('/g/missing', { language: 'mk' });

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Оваа теретана не постои или не е достапна.');
    expect(alert).toHaveTextContent('00-abc-01');
    expect(alert).not.toHaveTextContent('server English');
  });

  it('asks the API in the chosen language', async () => {
    let language: string | null = null;
    server.use(
      http.get(offersUrl, () => HttpResponse.json([])),
      http.get(gymUrl, ({ request }) => {
        language = request.headers.get('Accept-Language');
        return HttpResponse.json(publicGym({ tagline: null }));
      }),
    );

    await renderRoute('/g/iron-peak', { language: 'mk' });

    await screen.findByRole('heading', { name: 'Iron Peak' });
    expect(language).toBe('mk');
  });
});
