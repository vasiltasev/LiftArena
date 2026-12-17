import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { accountApi, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';
import { changes } from './AuditLogPage';

const gymId = ironPeak.gymId;

const access = (permissions: string[]) =>
  http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
    HttpResponse.json({ gymId, gymUserId: 'gu-owner', roles: ['Owner'], locationIds: [], permissions, gymReadOnly: false }),
  );

const refund = {
  id: 'a-2', occurredAt: '2026-12-17T17:04:00Z', action: 'Payment.Refunded', entityType: 'Payment', entityId: 'p-1', locationId: null,
  actor: { gymUserId: 'gu-owner', name: 'Vasil Tasev' }, subject: { gymUserId: 'gu-ana', name: 'Ana Petrovska' },
  before: { refunded: { amount: 0, currency: 'MKD' } },
  after: { refunded: { amount: 180000, currency: 'MKD' }, amount: { amount: 180000, currency: 'MKD' }, paid: { amount: 300000, currency: 'MKD' } },
  reason: 'Moved abroad',
};
const priceChange = {
  id: 'a-1', occurredAt: '2026-12-16T14:40:00Z', action: 'Offer.Changed', entityType: 'Plan', entityId: 'pl-1', locationId: null,
  actor: { gymUserId: 'gu-owner', name: 'Vasil Tasev' }, subject: null,
  before: { name: 'Monthly', price: { amount: 180000, currency: 'MKD' }, active: true },
  after: { name: 'Monthly', price: { amount: 199000, currency: 'MKD' }, active: true },
  reason: null,
};

describe('audit log', () => {
  it('lists entries with who, what, only the changed fields and the reason, filters by action, and loads older ones', async () => {
    const user = userEvent.setup();
    const asked: URLSearchParams[] = [];
    signedIn();
    server.use(
      access(['Audit.Read', 'Staff.Read']),
      http.get(api(`/api/v1/gyms/${gymId}/staff`), () =>
        HttpResponse.json([{ gymUserId: 'gu-owner', userId: 'u-1', firstName: 'Vasil', lastName: 'Tasev', email: 'v@example.com', status: 'Active', roles: ['Owner'], locationIds: [], maxSemiPersonalClients: 15 }]),
      ),
      http.get(api(`/api/v1/gyms/${gymId}/audit-log`), ({ request }) => {
        const query = new URL(request.url).searchParams;
        asked.push(query);
        if (query.get('cursor') === 'a-2') return HttpResponse.json({ items: [priceChange], nextCursor: null });
        if (query.get('action') === 'Offer.Changed') return HttpResponse.json({ items: [priceChange], nextCursor: null });
        return HttpResponse.json({ items: [refund], nextCursor: 'a-2' });
      }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/audit-log');

    const table = await screen.findByRole('table');
    const row = within(table).getByText('Payment refunded').closest('tr')!;
    expect(within(row).getByText('Vasil Tasev')).toBeInTheDocument();
    expect(within(row).getByText('Ana Petrovska')).toBeInTheDocument();
    expect(within(row).getByText(/Refunded:/).closest('li')).toHaveTextContent(/MKD\s0\.00 → MKD\s1,800\.00/);
    expect(within(row).getByText(/Paid:/).closest('li')).toHaveTextContent(/MKD\s3,000\.00/);
    expect(within(row).getByText('Reason: Moved abroad')).toBeInTheDocument();
    expect(asked[0]?.get('from')).toBeTruthy(); // last 30 days by default
    expect(screen.getByText(/can't be changed or deleted/)).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Show older' }));
    const change = (await within(table).findByText('Offer changed')).closest('tr')!;
    expect(within(change).getByText(/Price:/).closest('li')).toHaveTextContent(/MKD\s1,800\.00 → MKD\s1,990\.00/);
    expect(within(change).queryByText(/Name:/)).not.toBeInTheDocument(); // unchanged fields stay out

    await user.selectOptions(screen.getByLabelText('Action'), 'Offer changed');
    await waitFor(() => expect(within(screen.getByRole('table')).queryByText('Payment refunded')).not.toBeInTheDocument());
    expect(asked.at(-1)?.get('action')).toBe('Offer.Changed');

    await user.selectOptions(screen.getByLabelText('Period'), 'All time');
    await waitFor(() => expect(asked.at(-1)?.get('from')).toBeNull());
  });

  it('tells people without the permission that only owners and managers see it', async () => {
    signedIn();
    server.use(access(['Staff.Read']), ...accountApi());
    await renderRoute('/dashboard/audit-log');

    expect(await screen.findByText('Only owners and managers can see the audit log.')).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Audit log' })).not.toBeInTheDocument();
  });

  it('shows created things with their values and changes as old → new', () => {
    expect(changes(null, { name: 'Premium' })).toEqual([{ key: 'name', before: undefined, after: 'Premium', changed: false }]);
    expect(changes({ status: 'Active', note: 'x' }, { status: 'Suspended', note: 'x' })).toEqual([
      { key: 'status', before: 'Active', after: 'Suspended', changed: true },
    ]);
  });
});
