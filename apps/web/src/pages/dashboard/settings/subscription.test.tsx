import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { accountApi, ironPeak, me, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = ironPeak.gymId;
const mkd = (denars: number) => ({ amount: denars * 100, currency: 'MKD' });
const access = (permissions: string[], gymReadOnly = false) =>
  http.get(api(`/api/v1/gyms/${gymId}/me`), () => HttpResponse.json({ gymId, gymUserId: 'gu-1', roles: ['Owner'], locationIds: [], permissions, gymReadOnly }));
const owner = access(['Gym.Read', 'Settings.Manage', 'Billing.Manage']);
const plans = http.get(api('/api/v1/public/platform-plans'), () =>
  HttpResponse.json([
    { code: 'starter', name: 'Starter', monthlyPrice: mkd(1990), yearlyPrice: mkd(19900), maxLocations: 1, maxActiveMembers: 200, smsMonthlyQuota: 0, analyticsLevel: 'Basic' },
    { code: 'pro', name: 'Pro', monthlyPrice: mkd(3990), yearlyPrice: mkd(39900), maxLocations: 3, maxActiveMembers: 1000, smsMonthlyQuota: 300, analyticsLevel: 'Full' },
    { code: 'business', name: 'Business', monthlyPrice: mkd(7990), yearlyPrice: mkd(79900), maxLocations: null, maxActiveMembers: null, smsMonthlyQuota: 1000, analyticsLevel: 'Full' },
  ]),
);
const subscription = (over: Record<string, unknown> = {}) => ({
  gymStatus: 'Trial', trialEndsAt: '2026-12-20T10:00:00Z', paidUntil: null, planCode: null, interval: null, provider: null, status: null, currentPeriodEnd: null,
  cancelAtPeriodEnd: false, limits: { planCode: 'business', maxLocations: null, maxActiveMembers: null, smsMonthlyQuota: 1000, analyticsLevel: 'Full' },
  usage: { activeLocations: 1, activeMembers: 42 }, cardsAvailable: true, canOpenPortal: false, ...over,
});

afterEach(() => vi.restoreAllMocks());

describe('Settings → Subscription', () => {
  it('shows the trial and sends the owner to Stripe Checkout for the chosen plan and period', async () => {
    const user = userEvent.setup();
    const assign = vi.fn();
    vi.spyOn(window, 'location', 'get').mockReturnValue({ ...window.location, assign });
    let body: unknown;
    signedIn();
    server.use(
      owner,
      plans,
      http.get(api(`/api/v1/gyms/${gymId}/subscription`), () => HttpResponse.json(subscription())),
      http.post(api(`/api/v1/gyms/${gymId}/subscription/checkout`), async ({ request }) => {
        body = await request.json();
        return HttpResponse.json({ url: 'https://checkout.stripe.com/c/pay/abc' });
      }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/settings/subscription');

    expect(await screen.findByText(/Free trial until/)).toBeInTheDocument();
    expect(screen.getByText('42 (unlimited)')).toBeInTheDocument();
    await user.click(screen.getByRole('radio', { name: 'Yearly' }));
    expect(screen.getAllByText('Two months free')).toHaveLength(3);
    await user.click(screen.getByRole('button', { name: 'Choose Pro' }));

    await waitFor(() => expect(assign).toHaveBeenCalledWith('https://checkout.stripe.com/c/pay/abc'));
    expect(body).toEqual({ planCode: 'pro', interval: 'Year' });
  });

  it('a card plan is managed in the billing portal and shows its limits', async () => {
    const user = userEvent.setup();
    const assign = vi.fn();
    vi.spyOn(window, 'location', 'get').mockReturnValue({ ...window.location, assign });
    signedIn();
    server.use(
      owner,
      plans,
      http.get(api(`/api/v1/gyms/${gymId}/subscription`), () =>
        HttpResponse.json(subscription({
          gymStatus: 'Active', trialEndsAt: null, planCode: 'pro', interval: 'Month', provider: 'Stripe', status: 'Active', currentPeriodEnd: '2027-01-10T10:00:00Z',
          limits: { planCode: 'pro', maxLocations: 3, maxActiveMembers: 1000, smsMonthlyQuota: 300, analyticsLevel: 'Full' }, canOpenPortal: true,
        }))),
      http.post(api(`/api/v1/gyms/${gymId}/subscription/portal`), () => HttpResponse.json({ url: 'https://billing.stripe.com/p/session/xyz' })),
      ...accountApi(),
    );
    await renderRoute('/dashboard/settings/subscription');

    expect(await screen.findByRole('heading', { name: 'Pro plan' })).toBeInTheDocument();
    expect(screen.getByText('1 of 3')).toBeInTheDocument();
    expect(screen.getByText('Your current plan')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Choose/ })).not.toBeInTheDocument(); // plan changes go through the portal
    await user.click(screen.getByRole('button', { name: /Manage billing/ }));
    await waitFor(() => expect(assign).toHaveBeenCalledWith('https://billing.stripe.com/p/session/xyz'));
  });

  it('back from Checkout it waits for Stripe’s confirmation', async () => {
    let calls = 0;
    signedIn();
    server.use(
      owner,
      plans,
      http.get(api(`/api/v1/gyms/${gymId}/subscription`), () => {
        calls += 1;
        return HttpResponse.json(calls < 2 ? subscription() : subscription({ gymStatus: 'Active', planCode: 'pro', provider: 'Stripe', status: 'Active', interval: 'Month' }));
      }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/settings/subscription?checkout=done');

    expect(await screen.findByText(/Waiting for Stripe/)).toBeInTheDocument();
    expect(await screen.findByText('Payment confirmed. Your plan is active.', {}, { timeout: 5000 })).toBeInTheDocument();
  });

  it('a read-only gym’s banner leads the owner to the plans', async () => {
    signedIn();
    server.use(
      access(['Gym.Read', 'Settings.Manage', 'Billing.Manage'], true),
      plans,
      http.get(api(`/api/v1/gyms/${gymId}/subscription`), () => HttpResponse.json(subscription({ gymStatus: 'Suspended' }))),
      ...accountApi(),
    );
    await renderRoute('/dashboard/settings/general');

    expect(await screen.findByRole('link', { name: 'Choose a plan' })).toHaveAttribute('href', '/dashboard/settings/subscription');
  });
});

describe('platform admin', () => {
  it('records a bank transfer for a gym', async () => {
    const user = userEvent.setup();
    let body: unknown;
    signedIn();
    server.use(
      plans,
      http.get(api('/api/v1/admin/gyms'), () =>
        HttpResponse.json([{ gymId: 'g-9', slug: 'zen-flow', name: 'Zen Flow', status: 'Trial', trialEndsAt: '2026-12-20T10:00:00Z', paidUntil: null,
          createdAt: '2026-12-06T10:00:00Z', planCode: null, interval: null, provider: null, subscriptionStatus: null, currentPeriodEnd: null }])),
      http.post(api('/api/v1/admin/gyms/g-9/manual-payment'), async ({ request }) => {
        body = await request.json();
        return HttpResponse.json({});
      }),
      ...accountApi({ profile: { ...me, isPlatformAdmin: true } }),
    );
    await renderRoute('/admin');

    await user.click(await screen.findByRole('button', { name: 'Record bank transfer: Zen Flow' }));
    await user.selectOptions(screen.getByRole('combobox', { name: 'Plan' }), 'pro');
    await user.selectOptions(screen.getByRole('combobox', { name: 'Billing period' }), 'Year');
    await user.type(screen.getByLabelText('Paid until'), '2027-12-31');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(body).toEqual({ planCode: 'pro', interval: 'Year', paidUntil: '2027-12-31' }));
  });

  it('is closed to everyone else', async () => {
    signedIn();
    server.use(...accountApi());
    await renderRoute('/admin');

    expect(await screen.findByText('This page is for LiftArena staff only.')).toBeInTheDocument();
  });
});
