import { screen, waitFor, within } from '@testing-library/react';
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
    expect(body).toEqual({ planId: 'p-1', method: 'BankTransfer', startsOn: null, trainerGymUserId: null });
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

describe('selling at the desk (#119)', () => {
  const ymd = (d: Date) => d.toLocaleDateString('sv-SE');
  // A plan running until 10 days from now, ending during the day or exactly at local midnight.
  const endIn10Days = (hour: number) => {
    const now = new Date();
    return new Date(now.getFullYear(), now.getMonth(), now.getDate() + 10, hour);
  };

  it('says why the API refused a field instead of "check the highlighted fields"', async () => {
    const user = userEvent.setup();
    signedIn();
    server.use(
      http.post(api(`/api/v1/gyms/${gymId}/members/gu-1/plans`), () =>
        HttpResponse.json({ code: 'common.validation_failed', status: 400, errors: { startsOn: ['billing.start_invalid'] } }, { status: 400 }),
      ),
      ...base(),
      ...accountApi(),
    );
    await renderRoute('/dashboard/members/gu-1');

    await user.click(await screen.findByRole('button', { name: 'Sell offer' }));
    await user.selectOptions(screen.getByRole('combobox', { name: 'Offer' }), 'p-2');
    await user.click(screen.getByRole('button', { name: /Take payment/ }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Choose a start date from today up to 60 days ahead.');
  });

  it('starts the next plan the day after the running one ends during the day', async () => {
    const user = userEvent.setup();
    let body: Record<string, unknown> = {};
    const end = endIn10Days(14);
    const dayAfter = new Date(end.getFullYear(), end.getMonth(), end.getDate() + 1);
    signedIn();
    server.use(
      http.post(api(`/api/v1/gyms/${gymId}/members/gu-1/plans`), async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json({ plan: memberPlan(), payments: [], total: mkd(1800) }, { status: 201 });
      }),
      ...base([memberPlan({ currentPeriodEnd: end.toISOString() })]),
      ...accountApi(),
    );
    await renderRoute('/dashboard/members/gu-1');

    await user.click(await screen.findByRole('button', { name: 'Sell offer' }));
    expect(screen.queryByRole('button', { name: /Start when the current plan ends/ })).not.toBeInTheDocument(); // no offer chosen yet
    await user.selectOptions(screen.getByRole('combobox', { name: 'Offer' }), 'p-2');
    expect(screen.queryByRole('button', { name: /Start when the current plan ends/ })).not.toBeInTheDocument(); // not running
    await user.selectOptions(screen.getByRole('combobox', { name: 'Offer' }), 'p-1');
    await user.click(screen.getByRole('button', { name: /Start when the current plan ends/ }));

    expect(screen.getByLabelText('Starts on')).toHaveValue(ymd(dayAfter));
    expect(screen.queryByRole('button', { name: /Start when the current plan ends/ })).not.toBeInTheDocument(); // already chosen
    await user.click(screen.getByRole('button', { name: /Take payment/ }));
    await waitFor(() => expect(body.startsOn).toBe(ymd(dayAfter)));
  });

  it('starts the next plan on the same day when the running one ends at midnight', async () => {
    const user = userEvent.setup();
    const end = endIn10Days(0);
    signedIn();
    server.use(...base([memberPlan({ currentPeriodEnd: end.toISOString() })]), ...accountApi());
    await renderRoute('/dashboard/members/gu-1');

    await user.click(await screen.findByRole('button', { name: 'Sell offer' }));
    await user.selectOptions(screen.getByRole('combobox', { name: 'Offer' }), 'p-1');
    await user.click(screen.getByRole('button', { name: /Start when the current plan ends/ }));

    expect(screen.getByLabelText('Starts on')).toHaveValue(ymd(end));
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

const manager = http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
  HttpResponse.json({
    gymId, gymUserId: 'gu-manager', roles: ['Manager'], locationIds: [], gymReadOnly: false,
    permissions: ['Members.Read', 'Payments.Record', 'Payments.Refund', 'Commitment.Override', 'CheckIns.Scan', 'Catalog.Read'],
  }),
);
const payment = (over: Record<string, unknown> = {}) => ({
  id: 'pay-1', gymUserId: 'gu-1', memberPlanId: 'mp-1', receiptId: 'r-1', amount: mkd(1800), kind: 'Plan', method: 'Cash', status: 'Succeeded',
  description: 'Monthly', paidAt: '2026-12-01T10:00:00Z', refundedAmount: mkd(0), ...over,
});
const lifecyclePlan = (over: Record<string, unknown> = {}) =>
  memberPlan({ cancellationReason: null, commitmentOverridden: false, maxFreezeDaysPerYear: 30, freezeDaysLeft: 30, freeze: null, pastDueSince: null, paidByCard: false, ...over });

describe('plan lifecycle at the desk', () => {
  it('shows an ending and frozen plan, and lets a manager allow early cancellation with a reason', async () => {
    const user = userEvent.setup();
    let body: Record<string, unknown> = {};
    let overridden = false;
    signedIn();
    server.use(
      http.post(api(`/api/v1/gyms/${gymId}/member-plans/mp-1/override-commitment`), async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        overridden = true;
        return HttpResponse.json(lifecyclePlan({ commitmentEndsAt: '2027-06-01T10:00:00Z', commitmentOverridden: true }));
      }),
      http.get(api(`/api/v1/gyms/${gymId}/members/gu-1/plans`), () =>
        HttpResponse.json([
          lifecyclePlan({ commitmentEndsAt: '2027-06-01T10:00:00Z', commitmentOverridden: overridden }),
          lifecyclePlan({ id: 'mp-2', planName: 'Sauna 10', cancelAtPeriodEnd: true, cancellationReason: 'Moving away', freeze: { id: 'f-1', startsOn: '2026-12-20', endsOn: '2026-12-24', days: 5 } }),
        ])),
      manager,
      ...base(),
      ...accountApi(),
    );
    await renderRoute('/dashboard/members/gu-1');

    expect(await screen.findByText(/the member cancelled/)).toBeInTheDocument();
    expect(screen.getByText(/Moving away/)).toBeInTheDocument();
    expect(screen.getByText(/^Frozen from/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Allow early cancellation' }));
    const confirm = screen.getByRole('button', { name: 'Allow cancelling Monthly' });
    expect(confirm).toBeDisabled(); // a reason is required
    await user.type(screen.getByLabelText('Reason'), 'Injury');
    await user.click(confirm);

    expect(await screen.findByText(/early cancellation allowed$/)).toBeInTheDocument();
    expect(body).toEqual({ reason: 'Injury' });
  });

  it('front desk sees no override or refund buttons', async () => {
    signedIn();
    server.use(
      http.get(api(`/api/v1/gyms/${gymId}/members/gu-1/plans`), () => HttpResponse.json([lifecyclePlan({ commitmentEndsAt: '2027-06-01T10:00:00Z' })])),
      http.get(api(`/api/v1/gyms/${gymId}/payments`), () => HttpResponse.json({ items: [{ payment: payment(), memberName: 'Ana Petrovska', recordedByName: null }], page: 1, pageSize: 10, totalCount: 1 })),
      ...base(),
      ...accountApi(),
    );
    await renderRoute('/dashboard/members/gu-1');

    expect(await screen.findByText(/Minimum commitment until/)).toBeInTheDocument();
    expect(await screen.findByText(/· Cash/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Allow early cancellation' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Refund/ })).not.toBeInTheDocument();
  });

  it('refunds part of a cash payment once per open form', async () => {
    const user = userEvent.setup();
    const keys: string[] = [];
    let body: Record<string, unknown> = {};
    let refunded = 0;
    signedIn();
    server.use(
      http.post(api(`/api/v1/gyms/${gymId}/payments/pay-1/refund`), async ({ request }) => {
        keys.push(request.headers.get('Idempotency-Key') ?? '');
        body = (await request.json()) as Record<string, unknown>;
        refunded = 500;
        return HttpResponse.json(payment({ status: 'PartiallyRefunded', refundedAmount: mkd(500) }));
      }),
      http.get(api(`/api/v1/gyms/${gymId}/payments`), () =>
        HttpResponse.json({
          items: [{ payment: payment(refunded ? { status: 'PartiallyRefunded', refundedAmount: mkd(refunded) } : {}), memberName: 'Ana Petrovska', recordedByName: 'Elena' }],
          page: 1, pageSize: 10, totalCount: 1,
        })),
      manager,
      ...base([lifecyclePlan()]),
      ...accountApi(),
    );
    await renderRoute('/dashboard/members/gu-1');

    await user.click(await screen.findByRole('button', { name: /^Refund: Monthly/ }));
    expect(screen.getByText(/Hand the money back/)).toBeInTheDocument();
    const amount = screen.getByLabelText(/Amount in denars/);
    expect(amount).toHaveValue(1800); // everything that's left, by default
    await user.clear(amount);
    await user.type(amount, '2000');
    expect(screen.getByRole('button', { name: /^Refund MKD/ })).toBeDisabled(); // more than was paid
    await user.clear(amount);
    await user.type(amount, '500');
    await user.type(screen.getByLabelText('Reason (optional)'), 'Left early');
    await user.click(screen.getByRole('button', { name: /^Refund MKD\s500\.00/ }));

    expect(await screen.findByText(/MKD\s500\.00 refunded/)).toBeInTheDocument();
    expect(body).toEqual({ amount: mkd(500), reason: 'Left early' });
    expect(keys[0]).not.toBe('');
  });
});

describe('semi-personal at the desk', () => {
  it('needs a trainer with room and sends the choice with the sale', async () => {
    const user = userEvent.setup();
    let body: Record<string, unknown> = {};
    const withTrainer = {
      ...offer('p-3', 'Monthly with trainer', 3000),
      entitlements: [{ serviceId: 's-3', serviceName: 'Training with a trainer', serviceKind: 'SemiPersonal', allowanceType: 'Unlimited', quantity: null, period: null }],
    };
    signedIn();
    server.use(
      http.get(api(`/api/v1/gyms/${gymId}/plans`), () => HttpResponse.json([withTrainer])),
      http.get(api(`/api/v1/gyms/${gymId}/trainers`), () =>
        HttpResponse.json([
          { gymUserId: 'gu-t1', firstName: 'Marko', lastName: 'Ilievski', clients: 15, maxClients: 15, available: false },
          { gymUserId: 'gu-t2', firstName: 'Elena', lastName: 'Stojanova', clients: 3, maxClients: 15, available: true },
        ])),
      http.post(api(`/api/v1/gyms/${gymId}/members/gu-1/plans`), async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json({ plan: memberPlan(), payments: [], total: mkd(3000) }, { status: 201 });
      }),
      ...base(),
      ...accountApi(),
    );
    await renderRoute('/dashboard/members/gu-1');

    await user.click(await screen.findByRole('button', { name: 'Sell offer' }));
    await user.selectOptions(screen.getByRole('combobox', { name: 'Offer' }), 'p-3');
    const trainer = await screen.findByRole('combobox', { name: 'Trainer' });
    expect(await within(trainer).findByRole('option', { name: /Marko Ilievski · full/ })).toBeDisabled();
    expect(screen.getByRole('button', { name: /Take payment/ })).toBeDisabled();
    await user.selectOptions(trainer, 'gu-t2');
    await user.click(screen.getByRole('button', { name: /Take payment/ }));

    await waitFor(() => expect(body).toEqual({ planId: 'p-3', method: 'Cash', startsOn: null, trainerGymUserId: 'gu-t2' }));
  });
});

describe('booking blocks', () => {
  it('shows an active block and lifts it with a reason', async () => {
    const user = userEvent.setup();
    let lifted: unknown = null;
    signedIn();
    server.use(
      http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
        HttpResponse.json({ gymId, gymUserId: 'gu-desk', roles: ['FrontDesk'], locationIds: [], permissions: ['Members.Read', 'Bookings.Manage', 'Catalog.Read'], gymReadOnly: false }),
      ),
      http.get(api(`/api/v1/gyms/${gymId}/members/gu-1/restrictions`), () =>
        HttpResponse.json(
          lifted
            ? []
            : [{ id: 'r-1', reason: 'NoShows', startsAt: '2026-12-10T10:00:00Z', endsAt: '2026-12-17T10:00:00Z', active: true, liftedAt: null, liftedByGymUserId: null, liftReason: null }],
        ),
      ),
      http.post(api(`/api/v1/gyms/${gymId}/restrictions/r-1/lift`), async ({ request }) => {
        lifted = await request.json();
        return HttpResponse.json({ id: 'r-1', reason: 'NoShows', startsAt: '2026-12-10T10:00:00Z', endsAt: '2026-12-17T10:00:00Z', active: false, liftedAt: '2026-12-11T10:00:00Z', liftedByGymUserId: 'gu-desk', liftReason: 'Was ill' });
      }),
      ...base(),
      ...accountApi(),
    );
    await renderRoute('/dashboard/members/gu-1');

    expect(await screen.findByText(/Can't book classes until .*too many no-shows/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Lift block' }));
    expect(screen.getByRole('button', { name: 'Lift block' })).toBeDisabled(); // a reason is required
    await user.type(screen.getByLabelText('Reason (kept with the block)'), 'Was ill');
    await user.click(screen.getByRole('button', { name: 'Lift block' }));
    await waitFor(() => expect(lifted).toEqual({ reason: 'Was ill' }));
    await waitFor(() => expect(screen.queryByText(/Can't book classes/)).not.toBeInTheDocument());
  });
});

describe('trainer reassignment', () => {
  it('shows a planned change and lets a manager move the member now with a reason', async () => {
    const user = userEvent.setup();
    let sent: unknown = null;
    const semi = {
      ...memberPlan(),
      id: 'mp-semi',
      planName: 'Monthly with trainer',
      trainerGymUserId: 'gu-marko',
      trainerName: 'Marko Ilievski',
      nextTrainerGymUserId: 'gu-elena',
      nextTrainerName: 'Elena Stojanova',
      trainerChangesAt: '2027-01-05T10:00:00Z',
    };
    signedIn();
    server.use(
      http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
        HttpResponse.json({ gymId, gymUserId: 'gu-mgr', roles: ['Manager'], locationIds: [], permissions: ['Members.Read', 'Trainers.Reassign', 'Catalog.Read'], gymReadOnly: false }),
      ),
      http.get(api(`/api/v1/gyms/${gymId}/members/gu-1/plans`), () => HttpResponse.json(sent ? [{ ...semi, trainerGymUserId: 'gu-ivan', trainerName: 'Ivan Petrov', nextTrainerGymUserId: null, nextTrainerName: null, trainerChangesAt: null }] : [semi])),
      http.get(api(`/api/v1/gyms/${gymId}/trainers`), () =>
        HttpResponse.json([
          { gymUserId: 'gu-marko', firstName: 'Marko', lastName: 'Ilievski', clients: 3, maxClients: 15, available: true },
          { gymUserId: 'gu-ivan', firstName: 'Ivan', lastName: 'Petrov', clients: 2, maxClients: 15, available: true },
          { gymUserId: 'gu-full', firstName: 'Sara', lastName: 'Full', clients: 15, maxClients: 15, available: false },
        ]),
      ),
      http.post(api(`/api/v1/gyms/${gymId}/member-plans/mp-semi/reassign-trainer`), async ({ request }) => {
        sent = await request.json();
        return HttpResponse.json(semi);
      }),
      ...base(),
      ...accountApi(),
    );
    await renderRoute('/dashboard/members/gu-1');

    expect(await screen.findByText('Trainer: Marko Ilievski')).toBeInTheDocument();
    expect(screen.getByText(/→ Elena Stojanova from/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Reassign trainer' }));
    expect(screen.getByRole('option', { name: 'Sara Full (15/15)' })).toBeDisabled();
    expect(screen.queryByRole('option', { name: /Marko/ })).not.toBeInTheDocument(); // already the trainer
    await user.selectOptions(screen.getByLabelText('New trainer'), 'gu-ivan');
    expect(screen.getByRole('button', { name: 'Move now' })).toBeDisabled(); // a reason is required
    await user.type(screen.getByLabelText('Reason'), 'Marko left the gym');
    await user.click(screen.getByRole('button', { name: 'Move now' }));
    await waitFor(() => expect(sent).toEqual({ trainerGymUserId: 'gu-ivan', reason: 'Marko left the gym' }));
    expect(await screen.findByText('Trainer: Ivan Petrov')).toBeInTheDocument();
  });
});
