import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import type { GymResponse, MyGymResponse, OnboardingResponse } from '@liftarena/shared/api';
import { accountApi, brandingOf, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const newGymId = '0190a000-0000-7000-8000-0000000000ff';
const newGym: MyGymResponse = { gymId: newGymId, slug: 'ajron-pik', name: 'Ајрон Пик', gymStatus: 'Trial', myStatus: 'Active', roles: ['Owner'], homeLocationId: null };
const ownerPermissions = ['Gym.Read', 'Gym.Edit', 'Onboarding.Read', 'Branding.Edit', 'Settings.Manage', 'Locations.Read', 'Locations.Manage', 'LocationHours.Edit', 'Billing.Manage'];

const ownerAccess = http.get(api('/api/v1/gyms/:gymId/me'), ({ params }) =>
  HttpResponse.json({ gymId: params.gymId, gymUserId: 'gu-1', roles: ['Owner'], locationIds: [], permissions: ownerPermissions, gymReadOnly: false }),
);

function onboarding(overrides: Partial<Record<string, 'Done' | 'Todo' | 'ComingSoon'>> = {}): OnboardingResponse {
  const statuses = { details: 'Done', branding: 'Todo', location: 'Todo', catalog: 'Todo', payments: 'ComingSoon', waiver: 'ComingSoon', staff: 'ComingSoon', ...overrides } as const;
  const steps = Object.entries(statuses).map(([key, status]) => ({ key, status }));
  return { steps, completed: steps.every((s) => s.status !== 'Todo') };
}

const gymDetails: GymResponse = {
  id: newGymId, slug: 'ajron-pik', name: 'Ајрон Пик', tagline: 'Old tagline', defaultTimeZone: 'Europe/Skopje', currency: 'MKD',
  defaultLanguage: 'mk', status: 'Trial', trialEndsAt: '2026-12-23T10:00:00Z',
};

describe('creating a gym', () => {
  it('suggests a Latin address from a Cyrillic name, checks it, creates the gym and continues with branding', async () => {
    const user = userEvent.setup();
    let created: unknown;
    const checked: string[] = [];
    let gyms: MyGymResponse[] = [];
    signedIn();
    server.use(
      http.get(api('/api/v1/me/gyms'), () => HttpResponse.json(gyms)),
      ownerAccess,
      http.get(api('/api/v1/gyms/slug-availability'), ({ request }) => {
        const slug = new URL(request.url).searchParams.get('slug')!;
        checked.push(slug);
        return HttpResponse.json({ slug, available: true, reason: null });
      }),
      http.post(api('/api/v1/gyms'), async ({ request }) => {
        created = await request.json();
        gyms = [newGym];
        return HttpResponse.json(gymDetails, { status: 201 });
      }),
      http.get(api(`/api/v1/gyms/${newGymId}/onboarding`), () => HttpResponse.json(onboarding())),
      http.get(api(`/api/v1/gyms/${newGymId}/branding`), () => HttpResponse.json(brandingOf({ version: 0 }))),
      ...accountApi(), // shared handlers last: the first matching handler wins
    );
    const { router } = await renderRoute('/setup/new');

    await user.type(await screen.findByRole('textbox', { name: 'Gym name' }), 'Ајрон Пик');

    expect(screen.getByRole('textbox', { name: /Address of your gym/ })).toHaveValue('ajron-pik');
    expect(await screen.findByText('This address is free.')).toBeInTheDocument();
    expect(checked).toEqual(['ajron-pik']); // once, after typing stopped

    await user.click(screen.getByRole('button', { name: 'Create gym' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(`/setup/${newGymId}/branding`));
    expect(created).toEqual({ name: 'Ајрон Пик', slug: 'ajron-pik', defaultTimeZone: 'Europe/Skopje', defaultLanguage: 'en' });
    expect(localStorage.getItem('liftarena.currentGym')).toBe(newGymId);
    expect(await screen.findByRole('heading', { name: 'Branding' })).toBeInTheDocument();
  });

  it('keeps an address the owner typed themselves, and says when it is taken', async () => {
    const user = userEvent.setup();
    signedIn();
    server.use(
      http.get(api('/api/v1/gyms/slug-availability'), ({ request }) => {
        const slug = new URL(request.url).searchParams.get('slug')!;
        return HttpResponse.json({ slug, available: slug !== 'iron-peak', reason: slug === 'iron-peak' ? 'taken' : null });
      }),
      ...accountApi({ gyms: [] }), // shared handlers last: the first matching handler wins
    );
    await renderRoute('/setup/new');

    const address = await screen.findByRole('textbox', { name: /Address of your gym/ });
    await user.type(address, 'iron-peak');
    await user.type(screen.getByRole('textbox', { name: 'Gym name' }), 'Something else');

    expect(address).toHaveValue('iron-peak');
    expect(await screen.findByText('Another gym already uses this address. Try another one.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Create gym' })).toBeDisabled();
  });

  it('shows the server’s answer on the right field when someone took the address a moment earlier', async () => {
    const user = userEvent.setup();
    signedIn();
    server.use(
      http.get(api('/api/v1/gyms/slug-availability'), ({ request }) =>
        HttpResponse.json({ slug: new URL(request.url).searchParams.get('slug'), available: true, reason: null }),
      ),
      http.post(api('/api/v1/gyms'), () =>
        HttpResponse.json({ status: 409, code: 'tenancy.too_many_trial_gyms', title: 'Conflict' }, { status: 409, headers: { 'Content-Type': 'application/problem+json' } }),
      ),
      ...accountApi({ gyms: [] }), // shared handlers last: the first matching handler wins
    );
    await renderRoute('/setup/new');

    await user.type(await screen.findByRole('textbox', { name: 'Gym name' }), 'Third gym');
    await screen.findByText('This address is free.');
    await user.click(screen.getByRole('button', { name: 'Create gym' }));

    expect(await screen.findByText(/You already have two gyms on a free trial/)).toBeInTheDocument();
  });
});

describe('the setup wizard', () => {
  function wizardApi(steps = onboarding()) {
    return [
      ownerAccess,
      http.get(api(`/api/v1/gyms/${newGymId}/onboarding`), () => HttpResponse.json(steps)),
      http.get(api(`/api/v1/gyms/${newGymId}`), () => HttpResponse.json(gymDetails)),
      ...accountApi({ gyms: [newGym] }), // shared handlers last: the first matching handler wins
    ];
  }

  it('shows each step’s state, and "cash and bank transfer only" finishes the payments step', async () => {
    const user = userEvent.setup();
    let manual = false;
    signedIn();
    server.use(
      http.get(api(`/api/v1/gyms/${newGymId}/payments/account`), () =>
        HttpResponse.json({ status: 'NotConnected', chargesEnabled: false, payoutsEnabled: false, detailsSubmitted: false, onboardingCompletedAt: null, stripeConfigured: true }),
      ),
      http.post(api(`/api/v1/gyms/${newGymId}/onboarding/payments/manual-only`), () => {
        manual = true;
        return new HttpResponse(null, { status: 204 });
      }),
      ...wizardApi(onboarding({ branding: 'Done' })),
    );
    const { router } = await renderRoute(`/setup/${newGymId}/payments`);

    expect(await screen.findByRole('heading', { name: 'Payments', level: 1 })).toBeInTheDocument();
    expect(await screen.findByRole('button', { name: 'Connect Stripe' })).toBeInTheDocument();
    const steps = screen.getByRole('navigation', { name: 'Set up your gym' });
    expect(within(steps).getByRole('link', { name: /Branding: Done/ })).toBeInTheDocument();
    expect(within(steps).getByRole('link', { name: /Location and hours: To do/ })).toBeInTheDocument();
    expect(within(steps).getByRole('link', { current: 'step' })).toHaveTextContent('Payments');

    await user.click(screen.getByRole('button', { name: 'Use cash and bank transfer only' }));
    await waitFor(() => expect(router.state.location.pathname).toBe(`/setup/${newGymId}/waiver`));
    expect(manual).toBe(true);
  });

  it('offers to skip a step that isn’t done, and ends on the dashboard', async () => {
    const user = userEvent.setup();
    signedIn();
    server.use(...wizardApi(), http.get(api(`/api/v1/gyms/${newGymId}/locations`), () => HttpResponse.json([])));
    const { router } = await renderRoute(`/setup/${newGymId}/location`);

    await user.click(await screen.findByRole('button', { name: 'Skip for now' }));
    await waitFor(() => expect(router.state.location.pathname).toBe(`/setup/${newGymId}/catalog`));

    await router.navigate(`/setup/${newGymId}/staff`);
    await user.click(await screen.findByRole('button', { name: 'Go to the dashboard' }));
    await waitFor(() => expect(router.state.location.pathname).toBe('/dashboard'));
  });

  it('step 1 edits the details; clearing the tagline sends "" so the API removes it', async () => {
    const user = userEvent.setup();
    let body: unknown;
    signedIn();
    server.use(
      ...wizardApi(),
      http.patch(api(`/api/v1/gyms/${newGymId}`), async ({ request }) => {
        body = await request.json();
        return HttpResponse.json({ ...gymDetails, tagline: null });
      }),
    );
    const { router } = await renderRoute(`/setup/${newGymId}`);

    const tagline = await screen.findByRole('textbox', { name: /Tagline/ });
    expect(screen.getByRole('textbox', { name: 'Address of the gym page' })).toHaveAttribute('readonly');
    await user.clear(tagline);
    await user.click(screen.getByRole('button', { name: 'Next' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(`/setup/${newGymId}/branding`));
    expect(body).toEqual({ name: 'Ајрон Пик', tagline: '', defaultTimeZone: 'Europe/Skopje', defaultLanguage: 'mk' });
  });
});

describe('the dashboard checklist', () => {
  it('shows the owner what is left and continues at the first step to do', async () => {
    signedIn();
    server.use(
      ownerAccess,
      http.get(api(`/api/v1/gyms/${ironPeak.gymId}/onboarding`), () => HttpResponse.json(onboarding({ branding: 'Done' }))),
      ...accountApi(), // shared handlers last: the first matching handler wins
    );
    await renderRoute('/dashboard');

    expect(await screen.findByRole('heading', { name: 'Finish setting up Iron Peak' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /Continue setup/ })).toHaveAttribute('href', `/setup/${ironPeak.gymId}/location`);
  });

  it('is gone once everything available is done', async () => {
    let answered = false;
    signedIn();
    server.use(
      ownerAccess,
      http.get(api(`/api/v1/gyms/${ironPeak.gymId}/onboarding`), () => {
        answered = true;
        return HttpResponse.json(onboarding({ branding: 'Done', location: 'Done', catalog: 'Done', staff: 'Done' }));
      }),
      ...accountApi(), // shared handlers last: the first matching handler wins
    );
    const { queryClient } = await renderRoute('/dashboard');

    // Wait until the checklist was actually loaded (and rendered or not), instead of a fixed delay that can pass early.
    await waitFor(() => expect(answered).toBe(true));
    await waitFor(() => expect(queryClient.isFetching()).toBe(0));
    expect(screen.queryByRole('heading', { name: /Finish setting up/ })).not.toBeInTheDocument();
  });
});

describe('settings → rules', () => {
  it('saves with the loaded version and sends the rules that aren’t on the page back unchanged', async () => {
    const user = userEvent.setup();
    let ifMatch: string | null = null;
    let body: Record<string, unknown> = {};
    const settings = {
      paymentGracePeriodDays: 3, bookingOpensDaysBefore: 7, bookingClosesMinutesBefore: 30, cancellationCutoffHours: 12,
      waitlistPromotionCutoffHours: 2, appointmentApprovalTimeoutHours: 24, minGroupDecisionHours: 3, noShowLimit: 3,
      noShowWindowDays: 30, noShowBlockDays: 7, lateCancelCountsAsNoShow: false, autoCheckoutMinutes: 120,
      showOccupancyToMembers: true, lateToleranceMinutes: 10,
    };
    signedIn();
    server.use(
      ownerAccess,
      http.get(api(`/api/v1/gyms/${ironPeak.gymId}/settings`), () => HttpResponse.json({ settings, version: 41 })),
      http.put(api(`/api/v1/gyms/${ironPeak.gymId}/settings`), async ({ request }) => {
        ifMatch = request.headers.get('If-Match');
        body = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json({ settings: body, version: 42 });
      }),
      ...accountApi(), // shared handlers last: the first matching handler wins
    );
    await renderRoute('/dashboard/settings/rules');

    const grace = await screen.findByRole('textbox', { name: /Grace period/ });
    await user.clear(grace);
    await user.type(grace, '500');
    expect(screen.getByText('This value is outside the allowed range.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled();

    await user.clear(grace);
    await user.type(grace, '5');
    await user.click(screen.getByRole('checkbox', { name: /Show members how many people/ }));
    const decision = screen.getByRole('textbox', { name: /Minimum group size decided/ });
    await user.clear(decision);
    await user.type(decision, '6');
    await user.click(screen.getByRole('checkbox', { name: 'Late cancellations count as no-shows' }));
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(ifMatch).toBe('"41"'));
    expect(body).toEqual({
      ...settings,
      paymentGracePeriodDays: 5,
      showOccupancyToMembers: false,
      minGroupDecisionHours: 6,
      lateCancelCountsAsNoShow: !settings.lateCancelCountsAsNoShow,
    });
  });
});

describe('signing in without a gym', () => {
  it('lands on “Create your gym”', async () => {
    const user = userEvent.setup();
    server.use(
      http.post(api('/api/v1/auth/login'), () =>
        HttpResponse.json({ accessToken: 'a', accessTokenExpiresAt: '2030-01-01T00:00:00Z', refreshToken: 'r', refreshTokenExpiresAt: '2030-01-01T00:00:00Z' }),
      ),
      ...accountApi({ gyms: [] }), // shared handlers last: the first matching handler wins
    );
    const { router } = await renderRoute('/sign-in');

    await user.type(await screen.findByRole('textbox', { name: 'Email' }), 'new@owner.mk');
    await user.type(screen.getByLabelText('Password'), 'LiftArena-demo-1');
    await user.click(screen.getByRole('button', { name: 'Sign in' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/setup/new'));
    expect(await screen.findByRole('heading', { name: 'Create your gym' })).toBeInTheDocument();
  });
});
