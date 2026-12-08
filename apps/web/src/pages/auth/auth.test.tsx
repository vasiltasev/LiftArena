import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { getAccessToken, isSignedIn } from '@/auth/session';
import { accountApi, ironPeak, signedIn, zenFlow } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const tokens = { accessToken: 'a-1', accessTokenExpiresAt: '2026-12-08T10:15:00Z', refreshToken: 'r-1', refreshTokenExpiresAt: '2027-01-07T10:00:00Z' };

async function fillSignIn(email = 'ana@example.com', password = 'correct horse battery') {
  const user = userEvent.setup();
  await user.type(await screen.findByLabelText('Email'), email);
  await user.type(screen.getByLabelText('Password'), password);
  await user.click(screen.getByRole('button', { name: 'Sign in' }));
  return user;
}

describe('sign in', () => {
  it('signs in, names the device, and takes desk staff to the dashboard', async () => {
    let body: Record<string, unknown> = {};
    server.use(
      http.post(api('/api/v1/auth/login'), async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json(tokens);
      }),
      ...accountApi({ gyms: [ironPeak] }),
    );
    const { router } = await renderRoute('/sign-in');

    await fillSignIn();

    await waitFor(() => expect(router.state.location.pathname).toBe('/dashboard'));
    expect(getAccessToken()).toBe('a-1');
    expect(body).toMatchObject({ email: 'ana@example.com', deviceName: expect.any(String) });
  });

  it('takes members (no desk role) to their account page', async () => {
    server.use(http.post(api('/api/v1/auth/login'), () => HttpResponse.json(tokens)), ...accountApi({ gyms: [zenFlow] }));
    const { router } = await renderRoute('/sign-in');

    await fillSignIn();

    await waitFor(() => expect(router.state.location.pathname).toBe('/dashboard/account'));
  });

  it('returns to the page that asked for sign-in, but never to another website', async () => {
    server.use(http.post(api('/api/v1/auth/login'), () => HttpResponse.json(tokens)), ...accountApi());
    const { router } = await renderRoute(`/sign-in?next=${encodeURIComponent('//evil.example')}`);

    await fillSignIn();

    await waitFor(() => expect(router.state.location.pathname).toBe('/dashboard'));
  });

  it('offers to resend the confirmation when the email is not confirmed', async () => {
    server.use(
      http.post(api('/api/v1/auth/login'), () => HttpResponse.json({ code: 'identity.email_not_confirmed' }, { status: 403 })),
    );
    await renderRoute('/sign-in');

    await fillSignIn();

    expect(await screen.findByText('Confirm your email address first. Check your inbox.')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Send the link again' })).toHaveAttribute('href', '/check-inbox?email=ana%40example.com');
    expect(isSignedIn()).toBe(false);
  });

  it('sends signed-out visitors of the dashboard to sign in, remembering where they were going', async () => {
    const { router } = await renderRoute('/dashboard/account');

    await waitFor(() => expect(router.state.location.pathname).toBe('/sign-in'));
    expect(router.state.location.search).toBe(`?next=${encodeURIComponent('/dashboard/account')}`);
  });
});

describe('register', () => {
  async function fillRegistration() {
    const user = userEvent.setup();
    await user.type(await screen.findByLabelText('Email'), 'ana@example.com');
    await user.type(screen.getByLabelText('Password'), 'a long password');
    await user.type(screen.getByLabelText('First name'), 'Ana');
    await user.type(screen.getByLabelText('Last name'), 'Petrova');
    await user.type(screen.getByLabelText('Phone'), '70123456');
    await user.type(screen.getByLabelText('Date of birth'), '1998-04-21');
    await user.selectOptions(screen.getByLabelText('Gender'), 'Female');
    await user.click(screen.getByRole('button', { name: 'Create account' }));
  }

  it('sends every field, then shows "check your inbox"', async () => {
    let body: Record<string, unknown> = {};
    server.use(
      http.post(api('/api/v1/auth/register'), async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json({ userId: 'u-1' }, { status: 201 });
      }),
    );
    await renderRoute('/register');

    await fillRegistration();

    expect(await screen.findByRole('heading', { name: 'Check your inbox' })).toBeInTheDocument();
    expect(screen.getByText(/ana@example.com/)).toBeInTheDocument();
    expect(body).toEqual({
      email: 'ana@example.com',
      password: 'a long password',
      firstName: 'Ana',
      lastName: 'Petrova',
      phoneNumber: '+38970123456',
      dateOfBirth: '1998-04-21',
      gender: 'Female',
      preferredLanguage: 'en',
      emergencyContactName: null,
      emergencyContactPhone: null,
    });
  });

  it('shows field errors from the server on their fields', async () => {
    server.use(
      http.post(api('/api/v1/auth/register'), () =>
        HttpResponse.json({ code: 'common.validation_failed', errors: { email: ['common.email_invalid'] } }, { status: 400 }),
      ),
    );
    await renderRoute('/register');

    await fillRegistration();

    expect(await screen.findByText('Enter a valid email address.')).toBeInTheDocument();
    expect(screen.getByLabelText('Email')).toHaveAttribute('aria-invalid', 'true');
  });

  it('checks the fields with the shared schema before sending anything', async () => {
    const user = userEvent.setup();
    await renderRoute('/register', { language: 'mk' });

    await user.type(await screen.findByLabelText('Лозинка'), 'short');
    await user.click(screen.getByRole('button', { name: 'Направи сметка' }));

    expect(await screen.findByText('Најмалку 10 знаци.', { exact: false })).toBeInTheDocument();
  });
});

describe('email links', () => {
  it('confirms the email from the link, sending it once', async () => {
    let body: unknown;
    let calls = 0;
    server.use(
      http.post(api('/api/v1/auth/confirm-email'), async ({ request }) => {
        calls += 1;
        body = await request.json();
        return new HttpResponse(null, { status: 204 });
      }),
    );
    await renderRoute('/confirm-email?userId=u-1&token=abc');

    expect(await screen.findByRole('heading', { name: 'Email confirmed' })).toBeInTheDocument();
    expect(body).toEqual({ userId: 'u-1', token: 'abc' });
    expect(calls).toBe(1);
  });

  it('explains an expired confirmation link', async () => {
    server.use(http.post(api('/api/v1/auth/confirm-email'), () => HttpResponse.json({ code: 'identity.link_invalid' }, { status: 400 })));
    await renderRoute('/confirm-email?userId=u-1&token=old');

    expect(await screen.findByText('This link is invalid or has expired. Ask for a new one.')).toBeInTheDocument();
  });

  it('resends the confirmation, asking for the address when the page has none', async () => {
    let body: unknown;
    server.use(
      http.post(api('/api/v1/auth/resend-confirmation'), async ({ request }) => {
        body = await request.json();
        return new HttpResponse(null, { status: 202 });
      }),
    );
    const user = userEvent.setup();
    await renderRoute('/check-inbox');

    await user.type(await screen.findByLabelText('Email'), 'ana@example.com');
    await user.click(screen.getByRole('button', { name: 'Send the link again' }));

    expect(await screen.findByText(/a new link is on its way/)).toBeInTheDocument();
    expect(body).toEqual({ email: 'ana@example.com' });
  });

  it('asks for a reset link and gives the same answer for any address', async () => {
    server.use(http.post(api('/api/v1/auth/forgot-password'), () => new HttpResponse(null, { status: 202 })));
    const user = userEvent.setup();
    await renderRoute('/forgot-password');

    await user.type(await screen.findByLabelText('Email'), 'who@example.com');
    await user.click(screen.getByRole('button', { name: 'Send reset link' }));

    expect(await screen.findByText(/If who@example.com has an account/)).toBeInTheDocument();
  });

  it('sets a new password from the reset link and forgets this browser’s session', async () => {
    let body: unknown;
    server.use(
      http.post(api('/api/v1/auth/reset-password'), async ({ request }) => {
        body = await request.json();
        return new HttpResponse(null, { status: 204 });
      }),
    );
    signedIn();
    const user = userEvent.setup();
    const { router } = await renderRoute('/reset-password?userId=u-1&token=t-1');

    await user.type(await screen.findByLabelText('New password'), 'a brand new password');
    await user.click(screen.getByRole('button', { name: 'Save new password' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/sign-in'));
    expect(body).toEqual({ userId: 'u-1', token: 't-1', newPassword: 'a brand new password' });
    expect(isSignedIn()).toBe(false);
  });
});
