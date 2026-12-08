import { act, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { isSignedIn } from '@/auth/session';
import { i18n } from '@/lib/i18n';
import { accountApi, ironPeak, me, signedIn, zenFlow } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

async function openAccount(options?: Parameters<typeof accountApi>[0]) {
  signedIn();
  server.use(...accountApi(options));
  const result = await renderRoute('/dashboard/account');
  await screen.findByRole('heading', { name: 'My account' });
  return result;
}

describe('account page', () => {
  it('saves changed details and switches the app to the chosen language', async () => {
    let body: Record<string, unknown> = {};
    server.use(
      http.patch(api('/api/v1/me'), async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json({ ...me, ...body, emergencyContactName: 'Marko', emergencyContactPhone: '+38971000000' });
      }),
    );
    const user = userEvent.setup();
    await openAccount();

    const firstName = await screen.findByLabelText('First name');
    expect(firstName).toHaveValue('Ana');
    await user.type(screen.getByLabelText(/^Name/), 'Marko');
    await user.type(screen.getByLabelText(/^Phone \(optional\)/), '+38971000000');
    await user.selectOptions(screen.getByRole('combobox', { name: 'Language' }), 'mk');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(i18n.language).toBe('mk'));
    expect(body).toMatchObject({ firstName: 'Ana', preferredLanguage: 'mk', emergencyContactName: 'Marko', emergencyContactPhone: '+38971000000' });
  });

  it('keeps unsaved edits when a background refetch brings changes made elsewhere', async () => {
    const user = userEvent.setup();
    const { queryClient } = await openAccount();

    const firstName = await screen.findByLabelText('First name');
    await user.clear(firstName);
    await user.type(firstName, 'Marija');
    // Meanwhile the phone changed the last name; the window regains focus and GET /me is fetched again.
    server.use(http.get(api('/api/v1/me'), () => HttpResponse.json({ ...me, lastName: 'Petrovska' })));
    await act(() => queryClient.invalidateQueries());

    await waitFor(() => expect(screen.getByLabelText('Last name')).toHaveValue('Petrovska'));
    expect(screen.getByLabelText('First name')).toHaveValue('Marija');
  });

  it('wants both parts of the emergency contact', async () => {
    const user = userEvent.setup();
    await openAccount();

    await user.type(await screen.findByLabelText(/^Name/), 'Marko');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('This field is required.')).toBeInTheDocument();
  });

  it('lists my gyms with roles and switches the current one', async () => {
    const user = userEvent.setup();
    await openAccount({ gyms: [ironPeak, zenFlow] });

    const gyms = (await screen.findByRole('heading', { name: 'My gyms' })).closest('[data-slot="card"]') as HTMLElement;
    expect(await within(gyms).findByText('Owner')).toBeInTheDocument();
    expect(within(gyms).getByText('Trial')).toBeInTheDocument();
    expect(within(gyms).getByText('Current gym')).toBeInTheDocument();

    await user.click(within(gyms).getByRole('button', { name: 'Choose gym: Zen Flow' }));

    expect(localStorage.getItem('liftarena.currentGym')).toBe(zenFlow.gymId);
    expect(screen.getByRole('combobox', { name: 'Switch gym' })).toHaveValue(zenFlow.gymId);
  });

  it('logs out another device', async () => {
    let revoked = '';
    server.use(
      http.delete(api('/api/v1/me/sessions/:id'), ({ params }) => {
        revoked = String(params.id);
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const user = userEvent.setup();
    await openAccount();

    expect(await screen.findByText('This device')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Log out: iPhone' }));

    await waitFor(() => expect(revoked).toBe('s-2'));
    expect(screen.queryByRole('button', { name: 'Log out: Chrome on Windows' })).not.toBeInTheDocument();
  });

  it('reports a wrong current password on its field', async () => {
    server.use(
      http.post(api('/api/v1/me/change-password'), () => HttpResponse.json({ code: 'identity.wrong_password' }, { status: 400 })),
    );
    const user = userEvent.setup();
    await openAccount();

    await user.type(await screen.findByLabelText('Current password'), 'not it');
    await user.type(screen.getByLabelText('New password'), 'a brand new password');
    await user.click(screen.getByRole('button', { name: 'Change password' }));

    expect(await screen.findByText('The current password is wrong.')).toBeInTheDocument();
    expect(screen.getByLabelText('Current password')).toHaveAttribute('aria-invalid', 'true');
  });

  it('deletes the account after asking for the password, then signs out', async () => {
    let body: unknown;
    server.use(
      http.delete(api('/api/v1/me'), async ({ request }) => {
        body = await request.json();
        return new HttpResponse(null, { status: 204 });
      }),
      http.post(api('/api/v1/auth/logout'), () => new HttpResponse(null, { status: 204 })),
    );
    const user = userEvent.setup();
    const { router } = await openAccount();

    await user.click(await screen.findByRole('button', { name: 'Delete my account' }));
    await user.type(screen.getByLabelText('Enter your password to delete your account'), 'my password');
    await user.click(screen.getByRole('button', { name: 'Delete my account' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/'));
    expect(body).toEqual({ password: 'my password' });
    expect(isSignedIn()).toBe(false);
  });

  it('explains why a gym’s only owner can’t delete the account', async () => {
    server.use(http.delete(api('/api/v1/me'), () => HttpResponse.json({ code: 'identity.sole_owner' }, { status: 409 })));
    const user = userEvent.setup();
    await openAccount();

    await user.click(await screen.findByRole('button', { name: 'Delete my account' }));
    await user.type(screen.getByLabelText('Enter your password to delete your account'), 'my password');
    await user.click(screen.getByRole('button', { name: 'Delete my account' }));

    expect(await screen.findByText(/You're the only owner of a gym/)).toBeInTheDocument();
    expect(isSignedIn()).toBe(true);
  });
});

describe('sign out', () => {
  it('ends the session on the server and forgets it here', async () => {
    let sentToken = '';
    server.use(
      http.post(api('/api/v1/auth/logout'), async ({ request }) => {
        sentToken = ((await request.json()) as { refreshToken: string }).refreshToken;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const user = userEvent.setup();
    const { router } = await openAccount();

    await user.click(screen.getByRole('button', { name: 'Sign out' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/'));
    expect(sentToken).toBe('test-refresh');
    expect(isSignedIn()).toBe(false);
  });
});
