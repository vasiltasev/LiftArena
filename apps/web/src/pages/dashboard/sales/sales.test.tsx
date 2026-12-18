import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { accountApi, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = ironPeak.gymId;
const location = { id: 'loc-1', name: 'Centar', address: null, city: null, timeZone: 'Europe/Skopje', maxCapacity: null, isActive: true, hours: [] };

describe('sales', () => {
  it('shows the stock with a low-stock badge and lets the desk record a delivery but not damaged items', async () => {
    const user = userEvent.setup();
    let moved: unknown = null;
    signedIn();
    server.use(
      http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
        HttpResponse.json({ gymId, gymUserId: 'gu-desk', roles: ['FrontDesk'], locationIds: ['loc-1'], permissions: ['Sales.Use', 'CheckIns.Scan'], gymReadOnly: false }),
      ),
      http.get(api(`/api/v1/gyms/${gymId}/locations`), () => HttpResponse.json([location])),
      http.get(api(`/api/v1/gyms/${gymId}/stock`), () =>
        HttpResponse.json([{ productId: 'p-water', name: 'Water 0.5 l', quantity: moved ? 26 : 2, lowStockThreshold: 3, low: !moved }]),
      ),
      http.post(api(`/api/v1/gyms/${gymId}/stock-movements`), async ({ request }) => {
        moved = await request.json();
        return HttpResponse.json({ productId: 'p-water', name: 'Water 0.5 l', quantity: 26, lowStockThreshold: 3, low: false }, { status: 201 });
      }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/sales');

    const row = (await screen.findByRole('cell', { name: 'Water 0.5 l' })).closest('tr')!;
    expect(within(row).getByText('Low stock')).toBeInTheDocument();
    expect(within(screen.getByLabelText('What happened')).queryByRole('option', { name: 'Damaged' })).not.toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText('Product'), 'Water 0.5 l');
    await user.type(screen.getByLabelText('How many'), '24');
    await user.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(moved).toEqual({ productId: 'p-water', locationId: 'loc-1', delta: 24, reason: 'Delivery', note: null }));
    await waitFor(() => expect(within(screen.getByRole('cell', { name: 'Water 0.5 l' }).closest('tr')!).queryByText('Low stock')).not.toBeInTheDocument());
  });
});
