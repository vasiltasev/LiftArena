import { screen } from '@testing-library/react-native';
import AsyncStorage from '@react-native-async-storage/async-storage';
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
});
