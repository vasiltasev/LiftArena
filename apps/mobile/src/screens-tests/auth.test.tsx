import { fireEvent, screen, waitFor } from '@testing-library/react-native';
import { router } from 'expo-router';
import { getSessionStatus, endSession } from '@/auth/session';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { fakeApi, on, renderScreen } from '@/test/render';
import Register from '@/app/(auth)/register';
import SignIn from '@/app/(auth)/sign-in';

const tokens = { accessToken: 'a-1', accessTokenExpiresAt: '2026-12-08T10:15:00Z', refreshToken: 'r-1', refreshTokenExpiresAt: '2027-01-07T10:00:00Z' };

beforeAll(setupApi);
beforeEach(() => i18n.changeLanguage('en'));
afterEach(async () => {
  jest.restoreAllMocks();
  jest.clearAllMocks();
  await endSession();
});

describe('sign in', () => {
  it('signs in with the device name and goes to the start screen', async () => {
    const requests = fakeApi(on('POST', '/api/v1/auth/login', { status: 200, body: tokens }));
    await renderScreen(<SignIn />);

    await fireEvent.changeText(screen.getByLabelText('Email'), 'ana@example.com');
    await fireEvent.changeText(screen.getByLabelText('Password'), 'correct horse battery');
    await fireEvent.press(screen.getByText('Sign in'));

    await waitFor(() => expect(router.replace).toHaveBeenCalledWith('/'));
    expect(getSessionStatus()).toBe('signedIn');
    expect(requests[0]?.body).toMatchObject({ email: 'ana@example.com', deviceName: expect.any(String) });
  });

  it('offers to resend the confirmation for an unconfirmed email', async () => {
    fakeApi(on('POST', '/api/v1/auth/login', { status: 403, body: { code: 'identity.email_not_confirmed' } }));
    await renderScreen(<SignIn />);

    await fireEvent.changeText(screen.getByLabelText('Email'), 'ana@example.com');
    await fireEvent.changeText(screen.getByLabelText('Password'), 'correct horse battery');
    await fireEvent.press(screen.getByText('Sign in'));

    expect(await screen.findByText('Confirm your email address first. Check your inbox.')).toBeOnTheScreen();
    await fireEvent.press(screen.getByText('Send the link again'));
    expect(router.push).toHaveBeenCalledWith({ pathname: '/check-inbox', params: { email: 'ana@example.com' } });
  });
});

describe('register in three steps', () => {
  async function fillAccountStep() {
    await fireEvent.changeText(screen.getByLabelText('Email'), 'ana@example.com');
    await fireEvent.changeText(screen.getByLabelText('Password'), 'a long password');
    await fireEvent.press(screen.getByText('Next'));
  }

  async function fillDetailsStep() {
    await fireEvent.changeText(await screen.findByLabelText('First name'), 'Ana');
    await fireEvent.changeText(screen.getByLabelText('Last name'), 'Petrova');
    await fireEvent.changeText(screen.getByLabelText('Phone'), '+38970123456');
    await fireEvent.changeText(screen.getByLabelText('Date of birth'), '21041998');
    await fireEvent.press(screen.getByText('Female'));
    await fireEvent.press(screen.getByText('Next'));
  }

  it('validates each step before moving on', async () => {
    fakeApi();
    await renderScreen(<Register />);

    await fireEvent.press(screen.getByText('Next'));

    expect(await screen.findByText('Enter a valid email address.')).toBeOnTheScreen();
    expect(screen.getByText('Step 1 of 3')).toBeOnTheScreen();
  });

  it('sends every field after the last step and shows "check your inbox"', async () => {
    const requests = fakeApi(on('POST', '/api/v1/auth/register', { status: 201, body: { userId: 'u-1' } }));
    await renderScreen(<Register />);

    await fillAccountStep();
    await fillDetailsStep();
    expect(await screen.findByText('Step 3 of 3')).toBeOnTheScreen();
    await fireEvent.press(screen.getByText('Create account'));

    await waitFor(() => expect(router.replace).toHaveBeenCalledWith({ pathname: '/check-inbox', params: { email: 'ana@example.com' } }));
    expect(requests[0]?.body).toEqual({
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

  it('jumps back to the account step when the server refuses the email', async () => {
    fakeApi(
      on('POST', '/api/v1/auth/register', {
        status: 400,
        body: { code: 'common.validation_failed', errors: { email: ['common.email_invalid'] } },
      }),
    );
    await renderScreen(<Register />);

    await fillAccountStep();
    await fillDetailsStep();
    await fireEvent.press(await screen.findByText('Create account'));

    expect(await screen.findByText('Enter a valid email address.')).toBeOnTheScreen();
    expect(screen.getByText('Step 1 of 3')).toBeOnTheScreen();
  });
});
