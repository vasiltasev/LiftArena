import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { accountApi, me, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const tokens = { accessToken: 'demo-access', accessTokenExpiresAt: '2030-01-01T00:00:00Z', refreshToken: 'demo-refresh', refreshTokenExpiresAt: '2030-01-01T00:00:00Z' };
const demoOn = () => http.get(api('/api/v1/auth/demo'), () => HttpResponse.json({ enabled: true, roles: ['Owner', 'FrontDesk', 'Trainer', 'Member'] }));

describe('demo', () => {
  it('shows no demo when it is off', async () => {
    await renderRoute('/');
    expect(await screen.findByRole('heading', { level: 1 })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Log in as/ })).not.toBeInTheDocument();
  });

  it('logs a visitor in as the owner from the landing page and opens the dashboard', async () => {
    const user = userEvent.setup();
    let asked: unknown = null;
    server.use(
      demoOn(),
      http.post(api('/api/v1/auth/demo'), async ({ request }) => {
        asked = await request.json();
        return HttpResponse.json(tokens);
      }),
      ...accountApi({ profile: { ...me, isDemo: true } }),
    );
    const { router } = await renderRoute('/');

    expect(await screen.findByRole('button', { name: 'Log in as front desk' })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Log in as owner' }));
    await waitFor(() => expect(router.state.location.pathname).toBe('/dashboard'));
    expect(asked).toEqual({ role: 'Owner', deviceName: 'Demo' });
    expect(localStorage.getItem('liftarena.refreshToken')).toBe('demo-refresh');
    expect(await screen.findByText('Sample data, reset every night. Nothing you do here is real.')).toBeInTheDocument();
  });

  it('lets a demo person switch role from the banner; real people never see it', async () => {
    const user = userEvent.setup();
    let role = '';
    signedIn();
    server.use(
      demoOn(),
      http.post(api('/api/v1/auth/demo'), async ({ request }) => {
        role = ((await request.json()) as { role: string }).role;
        return HttpResponse.json(tokens);
      }),
      ...accountApi({ profile: { ...me, isDemo: true } }),
    );
    const { router } = await renderRoute('/dashboard/account');

    await screen.findByRole('option', { name: 'Member' }); // the roles load after the banner
    await user.selectOptions(screen.getByLabelText(/Switch role/), 'Member');
    await waitFor(() => expect(role).toBe('Member'));
    await waitFor(() => expect(router.state.location.pathname).toBe('/dashboard/account'));
  });

  it('shows no banner to real accounts', async () => {
    signedIn();
    server.use(...accountApi());
    await renderRoute('/dashboard/account');
    expect(await screen.findByRole('heading', { level: 1 })).toBeInTheDocument();
    expect(screen.queryByText(/reset every night/)).not.toBeInTheDocument();
  });
});
