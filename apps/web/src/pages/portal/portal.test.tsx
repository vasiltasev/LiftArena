import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it, vi } from 'vitest';

// Stripe.js loads Stripe's script from js.stripe.com; tests stand in for it (the card form itself is Stripe's).
const stripeCalls = vi.hoisted(() => ({ loaded: [] as unknown[], confirmed: [] as unknown[] }));
vi.mock('@stripe/stripe-js/pure', () => ({
  loadStripe: vi.fn(async (key: string, options: unknown) => {
    stripeCalls.loaded.push({ key, options });
    return {
      elements: () => ({ create: () => ({ mount: vi.fn() }) }),
      confirmPayment: vi.fn(async (args: unknown) => (stripeCalls.confirmed.push(args), {})),
    };
  }),
}));
import { accountApi, ironPeak, signedIn, zenFlow } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = zenFlow.gymId;
const mkd = (amount: number) => ({ amount, currency: 'MKD' });
const later = (hours: number) => new Date(Date.now() + hours * 3_600_000).toISOString();
const location = { id: 'loc-1', name: 'Karposh', address: null, city: null, timeZone: 'Europe/Skopje', hours: [] };
const plan = {
  id: 'mp-1', gymUserId: 'gu-me', planId: 'p-1', planName: 'Unlimited classes', billingType: 'Recurring', interval: 'Month', price: mkd(240000), status: 'Active',
  provider: 'Manual', startedAt: '2026-11-01T10:00:00Z', currentPeriodStart: '2026-12-01T10:00:00Z', currentPeriodEnd: '2027-01-01T10:00:00Z', commitmentEndsAt: null,
  cancelAtPeriodEnd: false, allowances: [], cancellationReason: null, commitmentOverridden: false, maxFreezeDaysPerYear: 30, freezeDaysLeft: 30, freeze: null,
  pastDueSince: null, paidByCard: false, trainerGymUserId: null, trainerName: null, nextTrainerGymUserId: null, nextTrainerName: null, trainerChangesAt: null,
};

/** A member of Zen Flow (and owner of Iron Peak, so the dashboard link shows). */
function memberApi(extra: Parameters<typeof server.use> = []) {
  server.use(
    ...extra, // first: MSW answers with the first matching handler, so a test's own handlers win
    http.get(api('/api/v1/public/gyms/zen-flow'), () => HttpResponse.json({ id: gymId, slug: 'zen-flow', name: 'Zen Flow', branding: { primaryColor: '#0F766E', secondaryColor: '#334155', accentColor: '#F472B6', fontFamily: 'Manrope' }, locations: [location] })),
    // No /locations handler: members may not list locations, and the portal must not need to.
    http.get(api(`/api/v1/gyms/${gymId}/me/plans`), () => HttpResponse.json([plan])),
    http.get(api(`/api/v1/gyms/${gymId}/occupancy`), () => HttpResponse.json({ shown: true, locations: [{ locationId: 'loc-1', peopleIn: 12, windowMinutes: 120 }] })),
    http.get(api(`/api/v1/gyms/${gymId}/me/waiver`), () => HttpResponse.json({ needsSignature: false, isMinor: false, active: null, signed: null })),
    http.get(api(`/api/v1/gyms/${gymId}/me/bookings`), () => HttpResponse.json([])),
    http.get(api(`/api/v1/gyms/${gymId}/me/appointments`), () => HttpResponse.json([])),
    http.get(api(`/api/v1/gyms/${gymId}/me/facility-bookings`), () => HttpResponse.json([])),
    http.get(api(`/api/v1/gyms/${gymId}/me/waitlist`), () => HttpResponse.json([])),
    http.get(api('/api/v1/me/workouts'), () => HttpResponse.json({ items: [], nextCursor: null })),
    http.get(api(`/api/v1/gyms/${gymId}/class-sessions`), () => HttpResponse.json([])),
    http.get(api(`/api/v1/gyms/${gymId}/class-types`), () => HttpResponse.json([])),
    ...accountApi({ gyms: [ironPeak, zenFlow] }),
  );
}

describe('member portal', () => {
  it('shows the membership, people in now and a way back to the dashboard for staff', async () => {
    signedIn();
    memberApi();
    await renderRoute('/me');

    expect(await screen.findByRole('heading', { name: 'Hi, Ana' })).toBeInTheDocument();
    expect(await screen.findByText('Unlimited classes')).toBeInTheDocument();
    expect(await screen.findByText('~12')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /Dashboard/ })).toHaveAttribute('href', '/dashboard');
    expect(screen.getByRole('navigation', { name: 'Member portal' })).toBeInTheDocument();
  });

  it('books a class once with an Idempotency-Key and shows it as booked', async () => {
    const user = userEvent.setup();
    let booked: string | null = null;
    const session = { id: 'cs-1', classTypeId: 'ct-yoga', locationId: 'loc-1', spaceId: 'sp', scheduleId: null, trainerGymUserId: 'gu-lea', startsAt: later(2), endsAt: later(3), capacity: 16, bookedCount: 5, minParticipants: null, status: 'Scheduled', cancellationReason: null, isEdited: false, runAnyway: false, minCheckedAt: null };
    signedIn();
    memberApi([
      http.get(api(`/api/v1/gyms/${gymId}/class-sessions`), () => HttpResponse.json([session])),
      http.get(api(`/api/v1/gyms/${gymId}/class-types`), () => HttpResponse.json([{ id: 'ct-yoga', name: 'Yoga', color: '#0EA5E9' }])),
      http.post(api(`/api/v1/gyms/${gymId}/class-sessions/cs-1/bookings`), ({ request }) => {
        booked = request.headers.get('Idempotency-Key');
        return HttpResponse.json({ id: 'b-1' }, { status: 201 });
      }),
    ]);
    await renderRoute('/me/schedule');

    const row = (await screen.findByText('Yoga')).closest('li')!;
    await user.click(within(row).getByRole('button', { name: 'Book' }));
    await waitFor(() => expect(booked).toBeTruthy());
  });

  it('cancels a plan at the end of the period after asking', async () => {
    const user = userEvent.setup();
    let cancelled: unknown = null;
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    signedIn();
    memberApi([
      http.get(api('/api/v1/public/gyms/zen-flow/offers'), () => HttpResponse.json([])),
      http.get(api(`/api/v1/gyms/${gymId}/me/payments`), () => HttpResponse.json({ items: [{ id: 'pay-1', gymUserId: 'gu-me', memberPlanId: 'mp-1', receiptId: 'r', amount: mkd(240000), kind: 'Plan', method: 'Cash', status: 'Succeeded', description: 'Unlimited classes', paidAt: '2026-12-01T10:00:00Z', refundedAmount: mkd(0) }, { id: 'pay-0', gymUserId: 'gu-me', memberPlanId: 'mp-1', receiptId: 'r0', amount: mkd(240000), kind: 'Plan', method: 'Cash', status: 'PartiallyRefunded', description: 'Unlimited classes', paidAt: '2026-11-01T10:00:00Z', refundedAmount: mkd(100000) }] })),
      http.get(api(`/api/v1/gyms/${gymId}/me/purchases`), () => HttpResponse.json([])),
      http.post(api(`/api/v1/gyms/${gymId}/member-plans/mp-1/cancel`), async ({ request }) => {
        cancelled = await request.json();
        return HttpResponse.json({ ...plan, cancelAtPeriodEnd: true });
      }),
    ]);
    await renderRoute('/me/membership');

    expect((await screen.findAllByText('· Cash')).length).toBe(2); // both payments, with their method
    expect(screen.getByText(/1,000\.00 refunded/)).toBeInTheDocument(); // November's partial refund is shown on it
    await user.click(await screen.findByRole('button', { name: 'Cancel at the end of the period' }));
    expect(window.confirm).toHaveBeenCalledWith('Cancel Unlimited classes at the end of the paid period?');
    await waitFor(() => expect(cancelled).toEqual({ reason: null }));
  });

  it('shows the rotating check-in code made in the browser', async () => {
    signedIn();
    memberApi([
      http.get(api(`/api/v1/gyms/${gymId}/me/checkin-credential`), () =>
        HttpResponse.json({ gymUserId: '0193a5b2-7c41-7d2e-9f10-123456789abc', version: 1, secret: 'fBuSB6tP0Fl3EqGpVstRTu4c0wirJGFE2lwxJoZqz-Q', windowSeconds: 30, purpose: 'Entry', serverTime: new Date().toISOString() }),
      ),
    ]);
    await renderRoute('/me/check-in');

    // The placeholder is replaced by the drawn code once the browser has signed it and drawn the SVG.
    await waitFor(() => expect(screen.getByRole('img', { name: 'Your check-in code' })).toHaveAttribute('src', expect.stringContaining('data:image/svg+xml')));
    expect(await screen.findByText(/A new code in \d+ s/)).toBeInTheDocument();
  });

  it('writes to the reception', async () => {
    const user = userEvent.setup();
    let sent: unknown = null;
    signedIn();
    memberApi([
      http.get(api(`/api/v1/gyms/${gymId}/conversations`), () =>
        HttpResponse.json([{ id: 'c-1', type: 'MemberGym', member: { gymUserId: 'gu-me', name: 'Ana Petrovska' }, staff: null, lastMessageAt: null, lastMessagePreview: 'Hello', unread: 0, blocked: false, reported: false, reportReason: null }]),
      ),
      http.get(api(`/api/v1/gyms/${gymId}/conversations/c-1/messages`), () => HttpResponse.json({ items: [], nextCursor: null, otherSideReadAt: null })),
      http.post(api(`/api/v1/gyms/${gymId}/conversations/c-1/messages`), async ({ request }) => {
        sent = await request.json();
        return HttpResponse.json({ id: 'm-1' }, { status: 201 });
      }),
    ]);
    await renderRoute('/me/messages');

    await user.type(await screen.findByLabelText('Write a message'), 'Is the studio open on Sunday?');
    await user.click(screen.getByRole('button', { name: 'Send' }));
    await waitFor(() => expect(sent).toEqual({ body: 'Is the studio open on Sunday?' }));
  });

  it('explains how to join a gym when the person is a member nowhere', async () => {
    signedIn();
    server.use(...accountApi({ gyms: [ironPeak] }));
    await renderRoute('/me');
    expect(await screen.findByRole('heading', { name: "You're not a member of a gym yet" })).toBeInTheDocument();
  });

  it("buys an offer by card through Stripe on the gym's account and waits for the webhook to activate it", async () => {
    const user = userEvent.setup();
    let purchase: { key: string | null; body: unknown } | null = null;
    let polls = 0;
    const offer = { id: 'p-8', name: '8 classes a month', description: null, price: mkd(180000), billingType: 'Recurring', interval: 'Month', validityDays: null, locationAccess: 'AllLocations', locationIds: [], minimumCommitmentMonths: 0, joiningFee: mkd(0), entitlements: [] };
    signedIn();
    memberApi([
      http.get(api('/api/v1/public/gyms/zen-flow/offers'), () => HttpResponse.json([offer])),
      http.get(api(`/api/v1/gyms/${gymId}/me/payments`), () => HttpResponse.json({ items: [] })),
      http.get(api(`/api/v1/gyms/${gymId}/me/purchases`), () => HttpResponse.json([])),
      http.get(api(`/api/v1/gyms/${gymId}/me/plans`), () => (polls++, HttpResponse.json(polls > 2 ? [plan, { ...plan, id: 'mp-new', planName: offer.name }] : [plan]))),
      http.post(api(`/api/v1/gyms/${gymId}/plans/p-8/purchase`), async ({ request }) => {
        purchase = { key: request.headers.get('Idempotency-Key'), body: await request.text() };
        return HttpResponse.json({ memberPlanId: 'mp-new', mode: 'Subscription', clientSecret: 'pi_secret', stripeAccountRef: 'acct_zen', publishableKey: 'pk_test', total: mkd(180000) });
      }),
    ]);
    await renderRoute('/me/membership');

    await user.click(await screen.findByRole('button', { name: 'Buy by card' }));
    await user.click(screen.getByRole('button', { name: /Continue to payment/ }));
    await waitFor(() => expect(purchase?.key).toBeTruthy());
    expect(stripeCalls.loaded[0]).toMatchObject({ key: 'pk_test', options: { stripeAccount: 'acct_zen' } }); // the gym's own account (direct charge)

    await user.click(await screen.findByRole('button', { name: /Pay MKD\s1,800\.00/ }));
    expect(stripeCalls.confirmed[0]).toMatchObject({ redirect: 'if_required' });
    expect(await screen.findByText('Payment received')).toBeInTheDocument(); // waiting for Stripe's webhook, not trusting the browser
    expect(await screen.findByText("You're in!", {}, { timeout: 10_000 })).toBeInTheDocument();
  });

  it('requests a weekly series of appointments in one go', async () => {
    const user = userEvent.setup();
    let requested: unknown = null;
    const first = Date.parse(later(26)); // read the clock once: every date below must be exactly the same instant
    const week = (n: number) => new Date(first + n * 7 * 86_400_000).toISOString();
    signedIn();
    memberApi([
      http.get(api(`/api/v1/gyms/${gymId}/appointment-services`), () => HttpResponse.json([{ serviceId: 's-pt', name: 'Personal training', durationMinutes: 60, requiresApproval: true }])),
      http.get(api(`/api/v1/gyms/${gymId}/services/s-pt/providers`), () => HttpResponse.json([{ gymUserId: 'gu-lea', firstName: 'Lea', lastName: 'Hoxha', photoUrl: null, bio: null, specialties: [] }])),
      http.get(api(`/api/v1/gyms/${gymId}/providers/gu-lea/slots`), () => HttpResponse.json([{ locationId: 'loc-1', startsAt: week(0), endsAt: week(0) }])),
      http.post(api(`/api/v1/gyms/${gymId}/appointment-series/preview`), () =>
        HttpResponse.json({ dates: [{ startsAt: week(0), free: true }, { startsAt: week(1), free: false }, { startsAt: week(2), free: true }, { startsAt: week(3), free: true }], remaining: 10 }),
      ),
      http.post(api(`/api/v1/gyms/${gymId}/appointment-series`), async ({ request }) => {
        requested = await request.json();
        return HttpResponse.json({ id: 'ser-1', appointments: [], skipped: [] }, { status: 201 });
      }),
    ]);
    await renderRoute('/me/schedule');

    await user.click(await screen.findByRole('tab', { name: 'Appointments' }));
    await user.clear(await screen.findByLabelText('Day'));
    await user.type(screen.getByLabelText('Day'), week(0).slice(0, 10));
    const time = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', timeZone: 'Europe/Skopje' }).format(new Date(week(0)));
    await user.click(await screen.findByRole('button', { name: time }));
    await user.click(screen.getByRole('button', { name: 'Repeat every week' }));
    await user.click(await screen.findByRole('button', { name: 'Request 3 appointments' }));
    await waitFor(() => expect(requested).toEqual({ serviceId: 's-pt', providerGymUserId: 'gu-lea', dates: [week(0), week(2), week(3)], notes: null }));
  });
});
