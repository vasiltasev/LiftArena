import { fireEvent, screen, waitFor } from '@testing-library/react-native';
import AsyncStorage from '@react-native-async-storage/async-storage';
import { router } from 'expo-router';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { fakeApi, on, renderScreen } from '@/test/render';
import Welcome from '@/app/(auth)/welcome';
import { DemoBanner } from '@/demo/demo';

const tokens = { accessToken: 'a', accessTokenExpiresAt: '2030-01-01T00:00:00Z', refreshToken: 'r', refreshTokenExpiresAt: '2030-01-01T00:00:00Z' };
const ironPeak = { gymId: 'g-1', slug: 'iron-peak', name: 'Iron Peak', gymStatus: 'Active', myStatus: 'Active', homeLocationId: null };
const me = (isDemo: boolean) => ({ id: 'u-1', email: 'elena@ironpeak.local', emailConfirmed: true, firstName: 'Elena', lastName: 'S', phoneNumber: '+38970111222', dateOfBirth: '1993-01-01', gender: 'Female', emergencyContactName: null, emergencyContactPhone: null, preferredLanguage: 'en', photoUrl: null, isPlatformAdmin: false, isDemo });

beforeAll(setupApi);
beforeEach(async () => {
  await i18n.changeLanguage('en');
  await AsyncStorage.clear();
});
afterEach(() => jest.clearAllMocks());

describe('demo', () => {
  it('the welcome screen offers the demo as a member or trainer only when it is on', async () => {
    const asked: unknown[] = [];
    fakeApi(
      on('GET', '/api/v1/auth/demo', { status: 200, body: { enabled: true, roles: ['Owner', 'FrontDesk', 'Trainer', 'Member'] } }),
      on('POST', '/api/v1/auth/demo', (r) => (asked.push(r.body), { status: 200, body: tokens })),
      on('GET', '/api/v1/me/gyms', { status: 200, body: [{ ...ironPeak, roles: ['Trainer'] }] }),
    );
    await renderScreen(<Welcome />);

    expect(await screen.findByText('Try the demo')).toBeOnTheScreen();
    expect(screen.queryByRole('button', { name: 'Owner' })).toBeNull(); // owners use the web
    await fireEvent.press(screen.getByRole('button', { name: 'Trainer' }));
    await waitFor(() => expect(router.replace).toHaveBeenCalledWith('/'));
    expect(asked[0]).toMatchObject({ role: 'Trainer' });
    expect(JSON.parse((await AsyncStorage.getItem('liftarena.selectedGym'))!)).toEqual({ id: 'g-1', slug: 'iron-peak', name: 'Iron Peak' });
  });

  it('hides the demo when it is off', async () => {
    fakeApi(on('GET', '/api/v1/auth/demo', { status: 200, body: { enabled: false, roles: [] } }));
    await renderScreen(<Welcome />);
    expect(await screen.findByRole('button', { name: 'Sign in' })).toBeOnTheScreen();
    expect(screen.queryByText('Try the demo')).toBeNull();
  });

  it('a demo member can switch to the trainer from the banner; real people see no banner', async () => {
    const asked: unknown[] = [];
    await AsyncStorage.setItem('liftarena.selectedGym', JSON.stringify({ id: 'g-1', slug: 'iron-peak', name: 'Iron Peak' }));
    fakeApi(
      on('GET', '/api/v1/me', { status: 200, body: me(true) }),
      on('GET', '/api/v1/me/gyms', { status: 200, body: [{ ...ironPeak, roles: ['Member'] }] }),
      on('POST', '/api/v1/auth/demo', (r) => (asked.push(r.body), { status: 200, body: tokens })),
    );
    await renderScreen(<DemoBanner />);
    expect(await screen.findByText('Sample gym, reset nightly')).toBeOnTheScreen();
    await fireEvent.press(await screen.findByRole('button', { name: 'Be the trainer' }));
    await waitFor(() => expect(asked[0]).toMatchObject({ role: 'Trainer' }));
  });

  it('shows no banner to real accounts', async () => {
    fakeApi(on('GET', '/api/v1/me', { status: 200, body: me(false) }));
    await renderScreen(<DemoBanner />);
    await waitFor(() => expect(screen.queryByText('Sample gym, reset nightly')).toBeNull());
  });
});
