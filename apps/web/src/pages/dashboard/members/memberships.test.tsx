import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { accountApi, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = ironPeak.gymId;
const mkd = (denars: number) => ({ amount: denars * 100, currency: 'MKD' });
const desk = http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
  HttpResponse.json({ gymId, gymUserId: 'gu-desk', roles: ['FrontDesk'], locationIds: [], permissions: ['Members.Read', 'Payments.Record', 'CheckIns.Scan', 'Catalog.Read'], gymReadOnly: false }),
);
const detail = {
  gymUserId: 'gu-1', userId: 'u-1', status: 'Active', joinedAt: '2026-11-01T10:00:00Z', notes: null, roles: ['Member'],
  profile: { userId: 'u-1', firstName: 'Ana', lastName: 'Petrovska', email: 'ana@example.com', phoneNumber: '+38970111222', dateOfBirth: '1995-04-12', gender: 'Female', preferredLanguage: 'mk', emergencyContactName: 'Marko', emergencyContactPhone: '+38970999888', photoUrl: null },
};
const offer = (id: string, name: string, denars: number, fee = 0) => ({
  id, name, description: null, price: mkd(denars), billingType: 'Recurring', interval: 'Month', validityDays: null, locationAccess: 'AllLocations', locationIds: [],
  minimumCommitmentMonths: 0, maxFreezeDaysPerYear: 0, joiningFee: mkd(fee), entitlements: [], isActive: true, version: 1,
});
const memberPlan = (over: Record<string, unknown> = {}) => ({
  id: 'mp-1', gymUserId: 'gu-1', planId: 'p-1', planName: 'Monthly', billingType: 'Recurring', interval: 'Month', price: mkd(1800), status: 'Active', provider: 'Manual',
  startedAt: '2026-12-01T10:00:00Z', currentPeriodStart: '2026-12-01T10:00:00Z', currentPeriodEnd: '2027-01-01T10:00:00Z', commitmentEndsAt: null, cancelAtPeriodEnd: false,
  allowances: [{ serviceId: 's-2', serviceName: 'Sauna', serviceKind: 'Facility', allowanceType: 'PerPeriod', quantity: 4, period: 'Month', used: 1, remaining: 3, resetsAt: '2027-01-01T00:00:00Z' }],
  ...over,
});

function base(plans: unknown[] = []) {
  return [
    desk,
    http.get(api(`/api/v1/gyms/${gymId}/members/gu-1`), () => HttpResponse.json(detail)),
    http.get(api(`/api/v1/gyms/${gymId}/members/gu-1/plans`), () => HttpResponse.json(plans)),
    http.get(api(`/api/v1/gyms/${gymId}/payments`), () => HttpResponse.json({ items: [], page: 1, pageSize: 10, totalCount: 0 })),
    http.get(api(`/api/v1/gyms/${gymId}/members/gu-1/waiver`), () => HttpResponse.json({ needsSignature: false, isMinor: false, active: null, signed: null })),
    http.get(api(`/api/v1/gyms/${gymId}/plans`), () => HttpResponse.json([offer('p-1', 'Monthly', 1800, 500), offer('p-2', 'Day pass', 300)])),
  ];
}

describe('selling at the desk', () => {
  it('shows the total with the joining fee and sends the same Idempotency-Key on a retry', async () => {
    const user = userEvent.setup();
    const keys: string[] = [];
    let body: Record<string, unknown> = {};
    let calls = 0;
    signedIn();
    server.use(
      http.post(api(`/api/v1/gyms/${gymId}/members/gu-1/plans`), async ({ request }) => {
        calls += 1;
        keys.push(request.headers.get('Idempotency-Key') ?? '');
        body = (await request.json()) as Record<string, unknown>;
        return calls === 1
          ? HttpResponse.error() // the answer gets lost on the way: the desk presses again
          : HttpResponse.json({ plan: memberPlan(), payments: [], total: mkd(2300) }, { status: 201 });
      }),
      ...base(),
      ...accountApi(),
    );
    await renderRoute('/dashboard/members/gu-1');

    await user.click(await screen.findByRole('button', { name: 'Sell offer' }));
    await user.selectOptions(screen.getByRole('combobox', { name: 'Offer' }), 'p-1');
    expect(screen.getByText('Joining fee (first time only)')).toBeInTheDocument();
    await user.click(screen.getByRole('radio', { name: /Bank transfer/ }));
    await user.click(screen.getByRole('button', { name: /Take payment: MKD\s2,300\.00/ }));
    expect(await screen.findByRole('alert')).toBeInTheDocument(); // the lost answer shows as an error

    await user.click(screen.getByRole('button', { name: /Take payment: MKD\s2,300\.00/ }));
    await waitFor(() => expect(calls).toBe(2));
    expect(keys[0]).not.toBe('');
    expect(keys[1]).toBe(keys[0]); // same sale, same key: the API sells it once
    expect(body).toEqual({ planId: 'p-1', method: 'BankTransfer', startsOn: null });
  });

  it('doesn’t add the joining fee for an offer the member already had', async () => {
    const user = userEvent.setup();
    signedIn();
    server.use(...base([memberPlan({ status: 'Expired' })]), ...accountApi());
    await renderRoute('/dashboard/members/gu-1');

    await user.click(await screen.findByRole('button', { name: 'Sell offer' }));
    await user.selectOptions(screen.getByRole('combobox', { name: 'Offer' }), 'p-1');

    expect(screen.queryByText('Joining fee (first time only)')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Take payment: MKD\s1,800\.00/ })).toBeInTheDocument();
  });

  it('shows what is left and renews a desk plan at the member’s price', async () => {
    const user = userEvent.setup();
    let renewed: Record<string, unknown> = {};
    signedIn();
    server.use(
      http.post(api(`/api/v1/gyms/${gymId}/member-plans/mp-1/renew`), async ({ request }) => {
        renewed = { key: request.headers.get('Idempotency-Key'), ...((await request.json()) as object) };
        return HttpResponse.json({ plan: memberPlan(), payments: [], total: mkd(1800) });
      }),
      ...base([memberPlan()]),
      ...accountApi(),
    );
    await renderRoute('/dashboard/members/gu-1');

    expect(await screen.findByText('3 left of 4 per month')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Renew: Monthly' }));
    await user.click(screen.getByRole('button', { name: /Take payment: MKD\s1,800\.00/ }));

    await waitFor(() => expect(renewed).toMatchObject({ method: 'Cash' }));
    expect(renewed.key).toBeTruthy();
  });
});

describe('front desk', () => {
  it('finds a member after two letters and opens them', async () => {
    const user = userEvent.setup();
    signedIn();
    server.use(
      desk,
      http.get(api(`/api/v1/gyms/${gymId}/members`), ({ request }) => {
        const search = new URL(request.url).searchParams.get('search');
        return HttpResponse.json({
          items: search === 'an' ? [{ gymUserId: 'gu-1', userId: 'u-1', firstName: 'Ana', lastName: 'Petrovska', email: 'ana@example.com', phoneNumber: '+38970111222', status: 'Active', joinedAt: '2026-11-01T10:00:00Z' }] : [],
          page: 1, pageSize: 8, totalCount: search === 'an' ? 1 : 0,
        });
      }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/front-desk');

    await user.type(await screen.findByRole('searchbox', { name: 'Find a member' }), 'an');
    expect(await screen.findByRole('link', { name: /Ana Petrovska/ })).toHaveAttribute('href', '/dashboard/members/gu-1');
  });
});
