import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import type { InvitationResponse, LocationResponse, StaffMemberResponse } from '@liftarena/shared/api';
import { accountApi, ironPeak, me, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = ironPeak.gymId;
const location = (id: string, name: string): LocationResponse => ({ id, name, address: null, city: null, timeZone: 'Europe/Skopje', maxCapacity: null, isActive: true, hours: [], version: 1 });
const centar = location('loc-1', 'Centar');
const aerodrom = location('loc-2', 'Aerodrom');
const ownerPermissions = ['Gym.Read', 'Staff.Read', 'Staff.Invite', 'Staff.Remove', 'Staff.AssignRoles', 'Locations.Read'];
const managerPermissions = ['Gym.Read', 'Staff.Read', 'Staff.Invite', 'Staff.Remove', 'Locations.Read'];

const person = (over: Partial<StaffMemberResponse>): StaffMemberResponse => ({
  gymUserId: 'gu-x', userId: 'u-x', firstName: 'Marko', lastName: 'Trajkovski', email: 'marko@example.com', status: 'Active',
  roles: ['Trainer'], locationIds: ['loc-1'], maxSemiPersonalClients: 15, ...over,
});

function staffApi({ roles = ['Owner'], permissions = ownerPermissions, locationIds = [] as string[], staff = [] as StaffMemberResponse[], invitations = [] as InvitationResponse[] } = {}) {
  return [
    http.get(api(`/api/v1/gyms/${gymId}/me`), () => HttpResponse.json({ gymId, gymUserId: 'gu-me', roles, locationIds, permissions, gymReadOnly: false })),
    http.get(api(`/api/v1/gyms/${gymId}/locations`), () => HttpResponse.json([centar, aerodrom])),
    http.get(api(`/api/v1/gyms/${gymId}/staff`), () => HttpResponse.json(staff)),
    http.get(api(`/api/v1/gyms/${gymId}/staff/invitations`), () => HttpResponse.json(invitations)),
  ];
}

describe('staff page', () => {
  it('the owner invites a trainer to a location, and can resend the invitation', async () => {
    const user = userEvent.setup();
    let body: unknown;
    let resent = '';
    const pending: InvitationResponse[] = [];
    signedIn();
    server.use(
      http.post(api(`/api/v1/gyms/${gymId}/staff/invitations`), async ({ request }) => {
        body = await request.json();
        pending.push({ id: 'inv-1', email: 'marko@example.com', role: 'Trainer', locationIds: ['loc-2'], expiresAt: '2026-12-16T10:00:00Z', expired: false });
        return HttpResponse.json(pending[0], { status: 201 });
      }),
      http.get(api(`/api/v1/gyms/${gymId}/staff/invitations`), () => HttpResponse.json(pending)),
      http.post(api(`/api/v1/gyms/${gymId}/staff/invitations/:id/resend`), ({ params }) => {
        resent = String(params.id);
        return HttpResponse.json(pending[0]);
      }),
      ...staffApi(),
      ...accountApi(),
    );
    await renderRoute('/dashboard/staff');

    await user.type(await screen.findByRole('textbox', { name: 'Email' }), 'Marko@Example.com');
    await user.click(screen.getByRole('button', { name: 'Send invitation' }));
    expect(screen.getByText('Choose at least one location.')).toBeInTheDocument(); // two locations: nothing picked yet

    await user.click(screen.getByRole('checkbox', { name: 'Aerodrom' }));
    await user.click(screen.getByRole('button', { name: 'Send invitation' }));

    await waitFor(() => expect(body).toEqual({ email: 'Marko@Example.com', role: 'Trainer', locationIds: ['loc-2'] }));
    await user.click(await screen.findByRole('button', { name: 'Resend: marko@example.com' }));
    await waitFor(() => expect(resent).toBe('inv-1'));
  });

  it('a manager invites only desk, trainers and specialists, to their own locations', async () => {
    signedIn();
    server.use(...staffApi({ roles: ['Manager'], permissions: managerPermissions, locationIds: ['loc-1'] }), ...accountApi());
    await renderRoute('/dashboard/staff');

    const role = await screen.findByRole('combobox', { name: 'Role' });
    expect(within(role).getAllByRole('option').map((o) => o.textContent)).toEqual(['Front desk', 'Trainer', 'Specialist']);
    expect(screen.getByRole('checkbox', { name: 'Centar' })).toBeChecked(); // the only location they run: preselected
    expect(screen.queryByRole('checkbox', { name: 'Aerodrom' })).not.toBeInTheDocument();
  });

  it('the owner edits roles and locations, and removes someone after confirming', async () => {
    const user = userEvent.setup();
    const calls: string[] = [];
    signedIn();
    server.use(
      http.put(api(`/api/v1/gyms/${gymId}/staff/gu-1/roles`), async ({ request }) => {
        calls.push(`roles ${JSON.stringify(await request.json())}`);
        return HttpResponse.json(person({ gymUserId: 'gu-1' }));
      }),
      http.put(api(`/api/v1/gyms/${gymId}/staff/gu-1/locations`), async ({ request }) => {
        calls.push(`locations ${JSON.stringify(await request.json())}`);
        return HttpResponse.json(person({ gymUserId: 'gu-1' }));
      }),
      http.delete(api(`/api/v1/gyms/${gymId}/staff/gu-1`), () => {
        calls.push('delete');
        return new HttpResponse(null, { status: 204 });
      }),
      ...staffApi({ staff: [person({ gymUserId: 'gu-1', roles: ['Member', 'Trainer'] })] }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/staff');

    await user.click(await screen.findByRole('button', { name: 'Edit: Marko Trajkovski' }));
    const editor = screen.getByRole('region', { name: 'Edit: Marko Trajkovski' });
    await user.click(within(editor).getByRole('checkbox', { name: 'Front desk' }));
    await user.click(within(editor).getByRole('checkbox', { name: 'Aerodrom' }));
    await user.click(within(editor).getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(calls).toEqual(['roles {"roles":["Trainer","FrontDesk"]}', 'locations {"locationIds":["loc-1","loc-2"]}']));

    await user.click(await screen.findByRole('button', { name: 'Remove: Marko Trajkovski' }));
    expect(screen.getByText(/If they also train here, they stay a member/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Remove Marko Trajkovski' }));
    await waitFor(() => expect(calls).toContain('delete'));
  });

  it('a manager can’t remove other managers, themselves, or people elsewhere, and can’t edit roles', async () => {
    signedIn();
    server.use(
      ...staffApi({
        roles: ['Manager'], permissions: managerPermissions, locationIds: ['loc-1'],
        staff: [
          person({ gymUserId: 'gu-me', firstName: 'Me', roles: ['Manager'] }),
          person({ gymUserId: 'gu-2', firstName: 'Other', roles: ['Manager'] }),
          person({ gymUserId: 'gu-3', firstName: 'Far', locationIds: ['loc-2'] }),
          person({ gymUserId: 'gu-4', firstName: 'Near' }),
        ],
      }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/staff');

    expect(await screen.findByRole('button', { name: 'Remove: Near Trajkovski' })).toBeInTheDocument();
    for (const name of ['Me', 'Other', 'Far']) {
      expect(screen.queryByRole('button', { name: `Remove: ${name} Trajkovski` })).not.toBeInTheDocument();
    }
    expect(screen.queryByRole('button', { name: /^Edit:/ })).not.toBeInTheDocument();
  });
});

describe('accepting an invitation', () => {
  const preview = (over: Record<string, unknown> = {}) =>
    http.post(api('/api/v1/invitations/preview'), () =>
      HttpResponse.json({ gymName: 'Iron Peak', gymSlug: 'iron-peak', role: 'Trainer', email: 'marko@example.com', locationNames: ['Centar'], accountExists: false, expiresAt: '2026-12-16T10:00:00Z', ...over }),
    );

  it('a new person creates the account on the page, is signed in, and is pointed to the app as a trainer', async () => {
    const user = userEvent.setup();
    let accepted: Record<string, unknown> = {};
    let loggedInAs = '';
    server.use(
      preview(),
      http.post(api('/api/v1/invitations/accept'), async ({ request }) => {
        accepted = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json({ gymId, gymSlug: 'iron-peak', gymName: 'Iron Peak', email: 'marko@example.com', roles: ['Trainer'] });
      }),
      http.post(api('/api/v1/auth/login'), async ({ request }) => {
        loggedInAs = ((await request.json()) as { email: string }).email;
        return HttpResponse.json({ accessToken: 'a', accessTokenExpiresAt: '2030-01-01T00:00:00Z', refreshToken: 'r', refreshTokenExpiresAt: '2030-01-01T00:00:00Z' });
      }),
      ...accountApi(),
    );
    await renderRoute('/invitations/accept?token=tok-123');

    expect(await screen.findByText('You’re invited to join Iron Peak.'.replace('’', "'"))).toBeInTheDocument();
    expect(screen.getByRole('textbox', { name: 'Email' })).toHaveAttribute('readonly');
    await user.type(screen.getByLabelText('Password'), 'correct horse battery');
    await user.type(screen.getByRole('textbox', { name: 'First name' }), 'Marko');
    await user.type(screen.getByRole('textbox', { name: 'Last name' }), 'Trajkovski');
    await user.type(screen.getByLabelText('Date of birth'), '1994-05-01');
    await user.selectOptions(screen.getByRole('combobox', { name: 'Gender' }), 'Male');
    await user.clear(screen.getByRole('textbox', { name: 'Phone' }));
    await user.type(screen.getByRole('textbox', { name: 'Phone' }), '+38970123456');
    await user.click(screen.getByRole('button', { name: 'Create account and accept' }));

    expect(await screen.findByText('Welcome to Iron Peak!')).toBeInTheDocument();
    expect(screen.getByText(/Trainers and specialists work in the LiftArena mobile app/)).toBeInTheDocument();
    expect(accepted).toMatchObject({ token: 'tok-123', password: 'correct horse battery', firstName: 'Marko', gender: 'Male' });
    expect(loggedInAs).toBe('marko@example.com');
  });

  it('asks someone with an account to sign in first, and brings them back here', async () => {
    server.use(preview({ accountExists: true }), ...accountApi());
    await renderRoute('/invitations/accept?token=tok-123');

    const signIn = await screen.findByRole('link', { name: 'Sign in to accept' });
    expect(signIn.getAttribute('href')).toBe(`/sign-in?next=${encodeURIComponent('/invitations/accept?token=tok-123')}`);
  });

  it('says so when signed in with another address', async () => {
    signedIn();
    server.use(preview({ accountExists: true }), ...accountApi({ profile: { ...me, email: 'ana@example.com' } }));
    await renderRoute('/invitations/accept?token=tok-123');

    expect(await screen.findByText(/signed in as ana@example.com, but the invitation is for marko@example.com/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Accept invitation' })).not.toBeInTheDocument();
  });

  it('explains an old or cancelled link', async () => {
    server.use(
      http.post(api('/api/v1/invitations/preview'), () =>
        HttpResponse.json({ status: 404, code: 'tenancy.invitation_invalid', title: 'Not found' }, { status: 404, headers: { 'Content-Type': 'application/problem+json' } }),
      ),
      ...accountApi(),
    );
    await renderRoute('/invitations/accept?token=old');

    expect(await screen.findByText(/This invitation link is invalid, was replaced by a newer one, or was cancelled/)).toBeInTheDocument();
  });
});

describe('wizard staff step', () => {
  it('“I have no staff to invite” is remembered and moves on to the dashboard', async () => {
    const user = userEvent.setup();
    let skipped = false;
    signedIn();
    server.use(
      http.post(api(`/api/v1/gyms/${gymId}/onboarding/staff/skip`), () => {
        skipped = true;
        return new HttpResponse(null, { status: 204 });
      }),
      http.get(api(`/api/v1/gyms/${gymId}/onboarding`), () =>
        HttpResponse.json({ steps: [{ key: 'staff', status: skipped ? 'Done' : 'Todo' }], completed: skipped }),
      ),
      ...staffApi({ permissions: [...ownerPermissions, 'Onboarding.Read'] }),
      ...accountApi(),
    );
    const { router } = await renderRoute(`/setup/${gymId}/staff`);

    expect(await screen.findByRole('button', { name: 'Send invitation' })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'I have no staff to invite' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/dashboard'));
    expect(skipped).toBe(true);
  });
});

describe('trainer limits', () => {
  it('a manager sets how many semi-personal members a trainer takes', async () => {
    const user = userEvent.setup();
    let body: unknown;
    signedIn();
    server.use(
      http.put(api(`/api/v1/gyms/${gymId}/staff/gu-x/client-limit`), async ({ request }) => {
        body = await request.json();
        return HttpResponse.json(person({ maxSemiPersonalClients: 10 }));
      }),
      ...staffApi({ roles: ['Manager'], permissions: [...managerPermissions, 'Staff.EditProfile'], locationIds: ['loc-1'], staff: [person({})] }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/staff');

    const limit = await screen.findByRole('spinbutton', { name: /Semi-personal members at a time/ });
    expect(limit).toHaveValue(15);
    await user.clear(limit);
    await user.type(limit, '10');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(body).toEqual({ maxSemiPersonalClients: 10 }));
  });

  it('others only read the limit', async () => {
    signedIn();
    server.use(...staffApi({ roles: ['Manager'], permissions: managerPermissions, locationIds: ['loc-1'], staff: [person({ maxSemiPersonalClients: 8 })] }), ...accountApi());
    await renderRoute('/dashboard/staff');

    expect(await screen.findByText('Takes up to 8 semi-personal members')).toBeInTheDocument();
    expect(screen.queryByRole('spinbutton')).not.toBeInTheDocument();
  });
});
