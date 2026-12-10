import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { accountApi, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = ironPeak.gymId;
const owner = http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
  HttpResponse.json({ gymId, gymUserId: 'gu-1', roles: ['Owner'], locationIds: [], permissions: ['Gym.Read', 'Settings.Manage', 'Billing.Manage'], gymReadOnly: false }),
);
const account = (over: Record<string, unknown>) => ({
  status: 'NotConnected', chargesEnabled: false, payoutsEnabled: false, detailsSubmitted: false, onboardingCompletedAt: null, stripeConfigured: true, ...over,
});

afterEach(() => vi.restoreAllMocks());

describe('Settings → Payments', () => {
  it('sends the owner to Stripe’s onboarding', async () => {
    const user = userEvent.setup();
    const assign = vi.fn();
    vi.spyOn(window, 'location', 'get').mockReturnValue({ ...window.location, assign });
    signedIn();
    server.use(
      owner,
      http.get(api(`/api/v1/gyms/${gymId}/payments/account`), () => HttpResponse.json(account({}))),
      http.post(api(`/api/v1/gyms/${gymId}/payments/connect`), () => HttpResponse.json({ url: 'https://connect.stripe.com/setup/s/abc' })),
      ...accountApi(),
    );
    await renderRoute('/dashboard/settings/payments');

    await user.click(await screen.findByRole('button', { name: 'Connect Stripe' }));
    await waitFor(() => expect(assign).toHaveBeenCalledWith('https://connect.stripe.com/setup/s/abc'));
  });

  it('back from Stripe it asks for the fresh status and shows it', async () => {
    const asked: (string | null)[] = [];
    signedIn();
    server.use(
      owner,
      http.get(api(`/api/v1/gyms/${gymId}/payments/account`), ({ request }) => {
        asked.push(new URL(request.url).searchParams.get('refresh'));
        return HttpResponse.json(account({ status: 'Ready', chargesEnabled: true, payoutsEnabled: false, detailsSubmitted: true }));
      }),
      http.get(api(`/api/v1/gyms/${gymId}/onboarding`), () => HttpResponse.json({ steps: [], completed: true })),
      ...accountApi(),
    );
    await renderRoute('/dashboard/settings/payments?stripe=return');

    expect(await screen.findByText(/Stripe still needs your bank details before it can pay out/)).toBeInTheDocument();
    expect(asked[0]).toBe('true');
    expect(screen.queryByRole('button', { name: 'Use cash and bank transfer only' })).not.toBeInTheDocument();
  });

  it('a server without Stripe keys offers cash and bank transfer only', async () => {
    const user = userEvent.setup();
    let manual = false;
    signedIn();
    server.use(
      owner,
      http.get(api(`/api/v1/gyms/${gymId}/payments/account`), () => HttpResponse.json(account({ stripeConfigured: false }))),
      http.post(api(`/api/v1/gyms/${gymId}/onboarding/payments/manual-only`), () => {
        manual = true;
        return new HttpResponse(null, { status: 204 });
      }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/settings/payments');

    expect(await screen.findByText(/aren't set up on this server yet/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Connect Stripe' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Use cash and bank transfer only' }));
    await waitFor(() => expect(manual).toBe(true));
  });
});
