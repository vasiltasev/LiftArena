import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { accountApi, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = ironPeak.gymId;
const access = (permissions: string[], roles = ['Manager'], locationIds: string[] = []) =>
  http.get(api(`/api/v1/gyms/${gymId}/me`), () => HttpResponse.json({ gymId, gymUserId: 'gu-me', roles, locationIds, permissions, gymReadOnly: false }));
const manager = ['Members.Read', 'Members.Edit', 'Settings.Manage', 'CheckIns.Scan'];
const person = (i: number, over: Record<string, unknown> = {}) => ({
  gymUserId: `gu-${i}`, userId: `u-${i}`, firstName: `Name${i}`, lastName: `Last${i}`, email: `p${i}@example.com`, phoneNumber: '+38970111222',
  status: 'Active', joinedAt: '2026-11-01T10:00:00Z', ...over,
});
const detail = (over: Record<string, unknown> = {}) => ({
  gymUserId: 'gu-1', userId: 'u-1', status: 'Active', joinedAt: '2026-11-01T10:00:00Z', notes: null, roles: ['Member'],
  profile: { userId: 'u-1', firstName: 'Ana', lastName: 'Petrovska', email: 'ana@example.com', phoneNumber: '+38970111222', dateOfBirth: '1995-04-12', gender: 'Female', preferredLanguage: 'mk', emergencyContactName: 'Marko', emergencyContactPhone: '+38970999888', photoUrl: null },
  ...over,
});

describe('members list', () => {
  it('searches after typing stops, filters by status and pages, all in the URL', async () => {
    const user = userEvent.setup();
    const asked: string[] = [];
    signedIn();
    server.use(
      access(manager),
      http.get(api(`/api/v1/gyms/${gymId}/members`), ({ request }) => {
        const url = new URL(request.url);
        asked.push(url.search);
        const page = Number(url.searchParams.get('page') ?? 1);
        return HttpResponse.json({ items: [person(page)], page, pageSize: 25, totalCount: 60 });
      }),
      ...accountApi(),
    );
    const { router } = await renderRoute('/dashboard/members');

    expect(await screen.findByText('60 members')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Name1 Last1' })).toHaveAttribute('href', '/dashboard/members/gu-1');

    await user.type(screen.getByRole('searchbox', { name: 'Search' }), 'ana');
    await waitFor(() => expect(router.state.location.search).toBe('?q=ana'));
    await waitFor(() => expect(asked.some((q) => q.includes('search=ana'))).toBe(true));
    expect(asked.filter((q) => q.includes('search=a')).length).toBeLessThanOrEqual(1); // one request after the pause, not one per letter

    await user.selectOptions(screen.getByRole('combobox', { name: 'Status' }), 'Suspended');
    await waitFor(() => expect(router.state.location.search).toBe('?q=ana&status=Suspended'));

    await user.click(screen.getByRole('button', { name: 'Next' }));
    await waitFor(() => expect(router.state.location.search).toContain('page=2'));
    expect(await screen.findByText('Page 2 of 3')).toBeInTheDocument();
  });

  it('front desk staff land on the Front desk page; managers keep the home page', async () => {
    signedIn();
    server.use(access(['Members.Read', 'CheckIns.Scan'], ['FrontDesk'], ['loc-1']), ...accountApi());
    const { router } = await renderRoute('/dashboard');

    await waitFor(() => expect(router.state.location.pathname).toBe('/dashboard/front-desk'));
  });
});

describe('member detail', () => {
  it('shows the profile and saves staff notes', async () => {
    const user = userEvent.setup();
    let body: Record<string, unknown> = {};
    signedIn();
    server.use(
      access(manager),
      http.get(api(`/api/v1/gyms/${gymId}/members/gu-1`), () => HttpResponse.json(detail())),
      http.get(api(`/api/v1/gyms/${gymId}/members/gu-1/plans`), () => HttpResponse.json([])),
      http.get(api(`/api/v1/gyms/${gymId}/members/gu-1/waiver`), () => HttpResponse.json({ needsSignature: true, isMinor: false, active: { id: 'w-1', version: 1, title: 'Waiver', body: 'Text', requiresResign: false, publishedAt: '2026-12-01T10:00:00Z' }, signed: null })),
      http.patch(api(`/api/v1/gyms/${gymId}/members/gu-1`), async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json(detail({ notes: 'Knee injury' }));
      }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/members/gu-1');

    expect(await screen.findByRole('heading', { name: 'Ana Petrovska' })).toBeInTheDocument();
    expect(screen.getByText('Marko, +38970999888')).toBeInTheDocument();
    await user.type(screen.getByRole('textbox', { name: 'Staff notes' }), 'Knee injury');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(body).toEqual({ notes: 'Knee injury', status: null }));
  });

  it('suspends only after a confirmation that names the person', async () => {
    const user = userEvent.setup();
    let body: Record<string, unknown> = {};
    signedIn();
    server.use(
      access(manager),
      http.get(api(`/api/v1/gyms/${gymId}/members/gu-1`), () => HttpResponse.json(detail())),
      http.get(api(`/api/v1/gyms/${gymId}/members/gu-1/plans`), () => HttpResponse.json([])),
      http.get(api(`/api/v1/gyms/${gymId}/members/gu-1/waiver`), () => HttpResponse.json({ needsSignature: true, isMinor: false, active: { id: 'w-1', version: 1, title: 'Waiver', body: 'Text', requiresResign: false, publishedAt: '2026-12-01T10:00:00Z' }, signed: null })),
      http.patch(api(`/api/v1/gyms/${gymId}/members/gu-1`), async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json(detail({ status: 'Suspended' }));
      }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/members/gu-1');

    await user.click(await screen.findByRole('button', { name: 'Suspend' }));
    expect(body).toEqual({}); // nothing sent yet
    await user.click(screen.getByRole('button', { name: 'Suspend Ana Petrovska' }));

    await waitFor(() => expect(body).toEqual({ notes: null, status: 'Suspended' }));
    expect(await screen.findByRole('button', { name: 'Reinstate' })).toBeInTheDocument();
  });

  it('front desk reads but doesn’t edit or suspend', async () => {
    signedIn();
    server.use(
      access(['Members.Read', 'CheckIns.Scan'], ['FrontDesk'], ['loc-1']),
      http.get(api(`/api/v1/gyms/${gymId}/members/gu-1`), () => HttpResponse.json(detail({ notes: 'Knee injury' }))),
      http.get(api(`/api/v1/gyms/${gymId}/members/gu-1/plans`), () => HttpResponse.json([])),
      http.get(api(`/api/v1/gyms/${gymId}/members/gu-1/waiver`), () => HttpResponse.json({ needsSignature: true, isMinor: false, active: { id: 'w-1', version: 1, title: 'Waiver', body: 'Text', requiresResign: false, publishedAt: '2026-12-01T10:00:00Z' }, signed: null })),
      http.get(api(`/api/v1/gyms/${gymId}/locations`), () => HttpResponse.json([{ id: 'loc-1', name: 'Centar', address: null, city: null, timeZone: 'Europe/Skopje', maxCapacity: null, isActive: true, hours: [] }])),
      http.get(api(`/api/v1/gyms/${gymId}/checkins/services`), () => HttpResponse.json([{ id: 's-1', name: 'Gym access' }])),
      http.get(api(`/api/v1/gyms/${gymId}/members/gu-1/checkin-status`), () => HttpResponse.json({ canEnter: false, denialReason: 'WaiverNotSigned', inGracePeriod: false })),
      ...accountApi(),
    );
    await renderRoute('/dashboard/members/gu-1');

    expect(await screen.findByText('Knee injury')).toBeInTheDocument();
    expect(screen.queryByRole('textbox', { name: 'Staff notes' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Suspend' })).not.toBeInTheDocument();
    expect(await screen.findByText('No memberships yet.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Sell offer' })).not.toBeInTheDocument(); // no Payments.Record here
    expect(await screen.findByText(/Not signed yet: check-in will be refused/)).toBeInTheDocument();
    // The check-in card at a glance (#43): why they'd be refused here, and the desk's buttons.
    expect(await screen.findByText(/The waiver isn't signed yet/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Check in' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Reset QR code' })).toBeInTheDocument();
    expect(screen.queryByText('Coming soon')).not.toBeInTheDocument();
  });
});
