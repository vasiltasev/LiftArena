import { fireEvent, screen } from '@testing-library/react-native';
import AsyncStorage from '@react-native-async-storage/async-storage';
import { router, useLocalSearchParams } from 'expo-router';
import * as SecureStore from 'expo-secure-store';
import type * as ReactNative from 'react-native';
import { endSession } from '@/auth/session';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { fakeApi, on, renderScreen } from '@/test/render';
import CheckIn from '@/app/(tabs)/check-in';

// The QR picture itself is react-native-svg; the test reads the text encoded in it.
jest.mock('react-native-qrcode-svg', () => {
  const { Text: MockText } = jest.requireActual<typeof ReactNative>('react-native');
  return { __esModule: true, default: ({ value }: { value: string }) => <MockText testID="qr">{value}</MockText> };
});

// The shared test vector (apps/api/tests/LiftArena.CheckIn.Tests/QrCodesTests.cs): window 59,366,400, 5 s into it.
const at = 59_366_400 * 30_000 + 5_000;
const credential = { gymUserId: '0193a5b2-7c41-7d2e-9f10-123456789abc', version: 1, secret: 'fBuSB6tP0Fl3EqGpVstRTu4c0wirJGFE2lwxJoZqz-Q', windowSeconds: 30, purpose: 'E', serverTime: new Date(at).toISOString() };
const expected = '1.0193a5b27c417d2e9f10123456789abc.59366400.E.8AAcAr3DTmLDY9u5zu_Lkw';
const me = on('GET', '/api/v1/me', { status: 200, body: { id: 'u-1', firstName: 'Ana', lastName: 'Petrova' } });

const realNow = Date.now.bind(Date);

/**
 * Moves the phone's clock to `start`, still ticking (a frozen Date.now would also freeze Testing Library's waits), but
 * 10× slower than real time: a busy machine can take over 20 s to run one test, which must not cross into the next
 * 30-second code window.
 */
function setClock(start: number) {
  const began = realNow();
  jest.spyOn(Date, 'now').mockImplementation(() => start + Math.floor((realNow() - began) / 10));
}

beforeAll(setupApi);
beforeEach(async () => {
  await i18n.changeLanguage('en');
  await AsyncStorage.setItem('liftarena.selectedGym', JSON.stringify({ id: 'g-1', slug: 'iron-peak', name: 'Iron Peak' }));
  setClock(at);
});
afterEach(async () => {
  jest.restoreAllMocks();
  await SecureStore.deleteItemAsync('liftarena.checkin.g-1');
});

describe('the check-in QR code', () => {
  it('shows the code for this 30-second window, made from the secret the API sent, and keeps the secret', async () => {
    fakeApi(on('GET', '/api/v1/gyms/g-1/me/checkin-credential', { status: 200, body: credential }), me);
    await renderScreen(<CheckIn />);

    expect(await screen.findByText(expected)).toBeOnTheScreen();
    expect(screen.getByText(/New code in 2[4-6] s/)).toBeOnTheScreen(); // the test clock runs slow, so this stays true while the test runs
    expect(await screen.findByText('Ana Petrova')).toBeOnTheScreen();
    expect(JSON.parse((await SecureStore.getItemAsync('liftarena.checkin.g-1'))!)).toMatchObject({ secret: credential.secret, version: 1 });
  });

  it('works offline from the stored secret, and corrects a wrong phone clock with the stored offset', async () => {
    // Stored earlier while the phone's clock was 2 minutes behind the server.
    await SecureStore.setItemAsync('liftarena.checkin.g-1', JSON.stringify({ gymUserId: credential.gymUserId, version: 1, secret: credential.secret, offsetMs: 120_000 }));
    setClock(at - 120_000);
    fakeApi(me); // the credential request fails: no connection
    await renderScreen(<CheckIn />);

    expect(await screen.findByText(expected)).toBeOnTheScreen();
  });

  it('signing out forgets the secret', async () => {
    fakeApi(on('GET', '/api/v1/gyms/g-1/me/checkin-credential', { status: 200, body: credential }), me);
    await renderScreen(<CheckIn />);
    await screen.findByText(expected);

    await endSession();
    expect(await SecureStore.getItemAsync('liftarena.checkin.g-1')).toBeNull();
  });

  it('staff show their time clock code (purpose T) on the Time clock segment, with when they clocked in', async () => {
    jest.mocked(useLocalSearchParams).mockReturnValue({ mode: 'clock' });
    fakeApi(
      on('GET', '/api/v1/gyms/g-1/me/checkin-credential', { status: 200, body: credential }),
      me,
      on('GET', '/api/v1/gyms/g-1/me', { status: 200, body: { gymId: 'g-1', gymUserId: credential.gymUserId, roles: ['Trainer'], locationIds: [], permissions: [], gymReadOnly: false } }),
      // Times come from the public gym page (everyone may read it; GET /locations is staff-only). UTC here, so the
      // clock-in reads 07:05; the Skopje fallback would say 08:05.
      on('GET', '/api/v1/public/gyms/iron-peak', { status: 200, body: { id: 'g-1', slug: 'iron-peak', name: 'Iron Peak', tagline: null, status: 'Active', branding: null, locations: [{ id: 'loc-1', name: 'Centar', address: null, city: null, timeZone: 'UTC', hours: [] }] } }),
      on('GET', '/api/v1/gyms/g-1/me/time-clock', { status: 200, body: { clockedIn: true, clockedInSince: '2026-12-14T07:05:00Z', locationId: 'loc-1', needsReview: 0 } }),
    );
    await renderScreen(<CheckIn />);

    expect(await screen.findByText('1.0193a5b27c417d2e9f10123456789abc.59366400.T.beyin7uYMXGINOElGaQxVA')).toBeOnTheScreen(); // the shared vector
    expect(await screen.findByText('Clocked in since 07:05')).toBeOnTheScreen();
    await fireEvent.press(screen.getByRole('tab', { name: 'Entry' }));
    expect(router.setParams).toHaveBeenCalledWith({ mode: undefined });
    jest.mocked(useLocalSearchParams).mockReturnValue({});
  });
});
