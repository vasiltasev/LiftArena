import { screen } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { accountApi, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = ironPeak.gymId;
const mkd = (amount: number) => ({ amount, currency: 'MKD' });

describe('dashboard home', () => {
  it('greets the owner and shows the last 30 days from the analytics read model', async () => {
    signedIn();
    server.use(
      http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
        HttpResponse.json({ gymId, gymUserId: 'gu-owner', roles: ['Owner'], locationIds: [], permissions: ['Analytics.Read', 'Settings.Manage'], gymReadOnly: false }),
      ),
      http.get(api(`/api/v1/gyms/${gymId}/onboarding`), () => HttpResponse.json({ steps: [], done: true })),
      http.get(api(`/api/v1/gyms/${gymId}/analytics/overview`), () =>
        HttpResponse.json({
          level: 'Full', from: '2026-11-19', to: '2026-12-18', days: [],
          kpis: { activeMembers: 148, newMembers: 6, cancellations: 1, churnPercent: 0.7, mrr: mkd(41230000), revenue: mkd(38900000), productRevenue: mkd(0),
            checkIns: 1204, fillRatePercent: 68, noShowRatePercent: 4, appointments: 31 },
        }),
      ),
      ...accountApi(),
    );
    await renderRoute('/dashboard');

    expect(await screen.findByRole('heading', { level: 1, name: /^Good (morning|afternoon|evening), / })).toBeInTheDocument();
    expect(await screen.findByText('148')).toBeInTheDocument();
    expect(screen.getByText('1204')).toBeInTheDocument();
    expect(screen.getByText(/MKD\s412,300\.00/)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /See analytics/ })).toHaveAttribute('href', '/dashboard/analytics');
    expect(screen.queryByText('success')).not.toBeInTheDocument(); // the old colour badges are gone
  });

  it('shows no numbers to people without analytics', async () => {
    signedIn();
    server.use(
      http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
        HttpResponse.json({ gymId, gymUserId: 'gu-t', roles: ['Trainer'], locationIds: [], permissions: ['Schedule.Read'], gymReadOnly: false }),
      ),
      ...accountApi(),
    );
    await renderRoute('/dashboard');

    expect(await screen.findByRole('heading', { level: 1 })).toBeInTheDocument();
    expect(screen.queryByText('Last 30 days')).not.toBeInTheDocument();
  });
});
