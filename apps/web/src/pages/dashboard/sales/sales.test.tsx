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
      http.get(api(`/api/v1/gyms/${gymId}/products`), () => HttpResponse.json([])),
      http.get(api(`/api/v1/gyms/${gymId}/sales`), () => HttpResponse.json([])),
      http.get(api(`/api/v1/gyms/${gymId}/cash-drawers/current`), () => new HttpResponse(null, { status: 204 })),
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
    await userEvent.click(await screen.findByRole('tab', { name: 'Stock' }));

    const row = (await screen.findByRole('cell', { name: 'Water 0.5 l' })).closest('tr')!;
    expect(within(row).getByText('Low stock')).toBeInTheDocument();
    expect(within(screen.getByLabelText('What happened')).queryByRole('option', { name: 'Damaged' })).not.toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText('Product'), 'Water 0.5 l');
    await user.type(screen.getByLabelText('How many'), '24');
    await user.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(moved).toEqual({ productId: 'p-water', locationId: 'loc-1', delta: 24, reason: 'Delivery', note: null }));
    await waitFor(() => expect(within(screen.getByRole('cell', { name: 'Water 0.5 l' }).closest('tr')!).queryByText('Low stock')).not.toBeInTheDocument());
  });

  it('sells at the till for cash into the open drawer, shows a non-fiscal receipt, and closes the drawer with the difference', async () => {
    const user = userEvent.setup();
    let sold = null as { body: unknown; key: string | null } | null;
    let closed: unknown = null;
    const water = { id: 'p-water', categoryId: null, name: 'Water 0.5 l', price: { amount: 6000, currency: 'MKD' }, trackStock: true, lowStockThreshold: 3, isActive: true };
    const drawer = { id: 'd-1', locationId: 'loc-1', openedAt: '2026-12-18T07:00:00Z', openingCash: { amount: 100000, currency: 'MKD' }, cashSales: { amount: 12000, currency: 'MKD' },
      cashRefunds: { amount: 0, currency: 'MKD' }, expectedCash: { amount: 112000, currency: 'MKD' }, closedAt: null, countedCash: null, difference: null, notes: null };
    signedIn();
    server.use(
      http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
        HttpResponse.json({ gymId, gymUserId: 'gu-desk', roles: ['FrontDesk'], locationIds: ['loc-1'], permissions: ['Sales.Use'], gymReadOnly: false }),
      ),
      http.get(api(`/api/v1/gyms/${gymId}/locations`), () => HttpResponse.json([location])),
      http.get(api(`/api/v1/gyms/${gymId}/products`), () => HttpResponse.json([water])),
      http.get(api(`/api/v1/gyms/${gymId}/sales`), () => HttpResponse.json([])),
      http.get(api(`/api/v1/gyms/${gymId}/cash-drawers/current`), () => (closed ? new HttpResponse(null, { status: 204 }) : HttpResponse.json(drawer))),
      http.post(api(`/api/v1/gyms/${gymId}/sales`), async ({ request }) => {
        sold = { body: await request.json(), key: request.headers.get('Idempotency-Key') };
        return HttpResponse.json(
          { id: 's-1', locationId: 'loc-1', gymUserId: null, method: 'Cash', total: { amount: 12000, currency: 'MKD' }, status: 'Completed', soldAt: '2026-12-18T09:00:00Z',
            lines: [{ productId: 'p-water', name: 'Water 0.5 l', quantity: 2, unitPrice: water.price, lineTotal: { amount: 12000, currency: 'MKD' } }], fiscal: false },
          { status: 201 },
        );
      }),
      http.post(api(`/api/v1/gyms/${gymId}/cash-drawers/d-1/close`), async ({ request }) => {
        closed = await request.json();
        return HttpResponse.json({ ...drawer, closedAt: '2026-12-18T15:00:00Z', countedCash: { amount: 111000, currency: 'MKD' }, difference: { amount: -1000, currency: 'MKD' } });
      }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/sales');

    await user.click(await screen.findByRole('button', { name: /Water 0.5 l/ }));
    await user.click(screen.getByRole('button', { name: /Water 0.5 l/ }));
    await user.click(screen.getByRole('button', { name: /Charge MKD\s120\.00/ }));
    await waitFor(() => expect(sold?.body).toEqual({ locationId: 'loc-1', gymUserId: null, method: 'Cash', lines: [{ productId: 'p-water', quantity: 2 }] }));
    expect(sold?.key).toBeTruthy();
    expect(await screen.findByText('Не е фискална сметка / Not a fiscal receipt')).toBeInTheDocument();

    await user.click(screen.getByRole('tab', { name: 'Cash drawer' }));
    expect(await screen.findByText(/MKD\s1,120\.00/)).toBeInTheDocument();
    await user.type(screen.getByLabelText('Counted (denars)'), '1110');
    await user.click(screen.getByRole('button', { name: 'Close the drawer' }));
    await waitFor(() => expect(closed).toEqual({ countedCash: { amount: 111000, currency: 'MKD' }, notes: null }));
    expect(await screen.findByText(/Difference: -MKD\s10\.00|Difference: MKD\s-10\.00/)).toBeInTheDocument();
  });

  it("charges a member's saved card at the till after the desk picks the member, without needing the drawer", async () => {
    const user = userEvent.setup();
    let sold: unknown = null;
    const water = { id: 'p-water', categoryId: null, name: 'Water 0.5 l', price: { amount: 6000, currency: 'MKD' }, trackStock: true, lowStockThreshold: 3, isActive: true };
    const ana = { gymUserId: 'gu-ana', userId: 'u-ana', firstName: 'Ana', lastName: 'Petrovska', email: 'ana@example.com', phoneNumber: '+38970000000', status: 'Active', joinedAt: '2026-11-01T00:00:00Z' };
    signedIn();
    server.use(
      http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
        HttpResponse.json({ gymId, gymUserId: 'gu-desk', roles: ['FrontDesk'], locationIds: ['loc-1'], permissions: ['Sales.Use', 'Members.Read'], gymReadOnly: false }),
      ),
      http.get(api(`/api/v1/gyms/${gymId}/locations`), () => HttpResponse.json([location])),
      http.get(api(`/api/v1/gyms/${gymId}/products`), () => HttpResponse.json([water])),
      http.get(api(`/api/v1/gyms/${gymId}/sales`), () => HttpResponse.json([])),
      http.get(api(`/api/v1/gyms/${gymId}/cash-drawers/current`), () => new HttpResponse(null, { status: 204 })),
      http.get(api(`/api/v1/gyms/${gymId}/members`), () => HttpResponse.json({ items: [ana], page: 1, pageSize: 5, totalCount: 1 })),
      http.post(api(`/api/v1/gyms/${gymId}/sales`), async ({ request }) => {
        sold = await request.json();
        return HttpResponse.json(
          { id: 's-2', locationId: 'loc-1', gymUserId: 'gu-ana', method: 'CardOnFile', total: { amount: 6000, currency: 'MKD' }, status: 'Completed', soldAt: '2026-12-18T09:00:00Z',
            lines: [{ productId: 'p-water', name: 'Water 0.5 l', quantity: 1, unitPrice: water.price, lineTotal: water.price }], fiscal: false },
          { status: 201 },
        );
      }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/sales');

    await user.click(await screen.findByRole('button', { name: /Water 0.5 l/ }));
    await user.click(screen.getByRole('radio', { name: 'Saved card' }));
    const charge = screen.getByRole('button', { name: /Charge MKD\s60\.00/ });
    expect(charge).toBeDisabled(); // no member yet
    await user.type(screen.getByLabelText('Whose card?'), 'Ana');
    await user.click(await screen.findByRole('button', { name: /Ana Petrovska/ }));
    expect(screen.getByText("Charged to Ana Petrovska's saved card")).toBeInTheDocument();
    await user.click(charge);
    await waitFor(() => expect(sold).toEqual({ locationId: 'loc-1', gymUserId: 'gu-ana', method: 'CardOnFile', lines: [{ productId: 'p-water', quantity: 1 }] }));
  });

  it('tells the desk to open the drawer when no drawer is open (the API answers 204), and offers to open it', async () => {
    const user = userEvent.setup();
    const water = { id: 'p-water', categoryId: null, name: 'Water 0.5 l', price: { amount: 6000, currency: 'MKD' }, trackStock: true, lowStockThreshold: 3, isActive: true };
    signedIn();
    server.use(
      http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
        HttpResponse.json({ gymId, gymUserId: 'gu-desk', roles: ['FrontDesk'], locationIds: ['loc-1'], permissions: ['Sales.Use'], gymReadOnly: false }),
      ),
      http.get(api(`/api/v1/gyms/${gymId}/locations`), () => HttpResponse.json([location])),
      http.get(api(`/api/v1/gyms/${gymId}/products`), () => HttpResponse.json([water])),
      http.get(api(`/api/v1/gyms/${gymId}/sales`), () => HttpResponse.json([])),
      http.get(api(`/api/v1/gyms/${gymId}/cash-drawers/current`), () => new HttpResponse(null, { status: 204 })),
      ...accountApi(),
    );
    await renderRoute('/dashboard/sales');

    await user.click(await screen.findByRole('button', { name: /Water 0.5 l/ }));
    expect(await screen.findByText('Open the cash drawer first (Cash drawer tab).')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Charge/ })).toBeDisabled();

    await user.click(screen.getByRole('tab', { name: 'Cash drawer' }));
    expect(await screen.findByLabelText(/Opening cash|Starting cash/)).toBeInTheDocument();
  });
});
