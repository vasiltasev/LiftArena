import { screen } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { accountApi, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = ironPeak.gymId;
const mkd = (amount: number) => ({ amount, currency: 'MKD' });
const overview = (level: string) => ({
  level, from: '2026-11-19', to: '2026-12-18',
  kpis: { activeMembers: 143, newMembers: 12, cancellations: 3, churnPercent: 2.1, mrr: mkd(25740000), revenue: mkd(31200000), productRevenue: mkd(820000), checkIns: 2310,
    fillRatePercent: 78.5, noShowRatePercent: 6, appointments: 40 },
  days: [{ date: '2026-12-17', activeMembers: 142, mrr: mkd(25600000), revenue: mkd(900000), productRevenue: mkd(30000), checkIns: 80 },
    { date: '2026-12-18', activeMembers: 143, mrr: mkd(25740000), revenue: mkd(400000), productRevenue: mkd(20000), checkIns: 40 }],
});

function access(permissions: string[]) {
  return http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
    HttpResponse.json({ gymId, gymUserId: 'gu-owner', roles: ['Owner'], locationIds: [], permissions, gymReadOnly: false }),
  );
}

describe('analytics', { timeout: 30_000 }, () => {
  it('shows the KPI cards, the heatmap with numbers on every cell, and the breakdowns on the full tier', async () => {
    signedIn();
    server.use(
      access(['Analytics.Read', 'Billing.Manage']),
      http.get(api(`/api/v1/gyms/${gymId}/locations`), () => HttpResponse.json([])),
      http.get(api(`/api/v1/gyms/${gymId}/analytics/overview`), () => HttpResponse.json(overview('Full'))),
      http.get(api(`/api/v1/gyms/${gymId}/analytics/heatmap`), () => HttpResponse.json([{ weekday: 0, hour: 18, checkIns: 42 }])),
      http.get(api(`/api/v1/gyms/${gymId}/analytics/breakdown`), ({ request }) => {
        const kind = new URL(request.url).searchParams.get('kind');
        if (kind === 'Method') return HttpResponse.json([{ label: 'Cash', value: 21000000, extra: 0 }]);
        if (kind === 'ClassType') return HttpResponse.json([{ label: 'Spin', value: 30, extra: 40 }]);
        if (kind === 'Trainer') return HttpResponse.json([{ label: 'Marko Ilievski', value: 12, extra: 600 }]);
        return HttpResponse.json([{ label: 'SemiPersonal', value: 12000000, extra: 0 }]);
      }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/analytics');

    // The first render loads the lazy page with Recharts (a large chunk): slow on a busy machine.
    expect(await screen.findByText('143', {}, { timeout: 12_000 })).toBeInTheDocument();
    expect(screen.getByText(/MKD\s257,400\.00/)).toBeInTheDocument();
    expect(screen.getByText('78.5 %')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Download CSV' })).toBeInTheDocument();
    expect(await screen.findByRole('cell', { name: '18:00 · 42 check-ins' })).toBeInTheDocument();
    expect(await screen.findByText('Spin')).toBeInTheDocument();
    expect(screen.getByText('30 / 40 · 75 %')).toBeInTheDocument();
    expect(screen.getByText('12 classes · 10 h appointments')).toBeInTheDocument();
    expect(screen.getByText('Cash')).toBeInTheDocument();
    expect(screen.getByText(/MKD\s210,000\.00/)).toBeInTheDocument();
  });

  it('shows only the KPI cards and a note about the full analytics on the Starter plan', async () => {
    const asked: string[] = [];
    signedIn();
    server.use(
      access(['Analytics.Read', 'Billing.Manage']),
      http.get(api(`/api/v1/gyms/${gymId}/locations`), () => HttpResponse.json([])),
      http.get(api(`/api/v1/gyms/${gymId}/analytics/overview`), () => HttpResponse.json(overview('Basic'))),
      http.get(api(`/api/v1/gyms/${gymId}/analytics/*`), ({ request }) => {
        asked.push(request.url);
        return HttpResponse.json([]);
      }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/analytics');

    expect(await screen.findByText(/Pro and Business add charts/, {}, { timeout: 12_000 })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'See plans' })).toHaveAttribute('href', '/dashboard/settings/subscription');
    expect(screen.queryByRole('button', { name: 'Download CSV' })).not.toBeInTheDocument();
    expect(screen.queryByText('Busy hours (check-ins)')).not.toBeInTheDocument();
    expect(asked).toEqual([]); // no heatmap or breakdown requests
  });
});
