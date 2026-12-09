import { fireEvent, screen, waitFor } from '@testing-library/react-native';
import AsyncStorage from '@react-native-async-storage/async-storage';
import { router } from 'expo-router';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { fakeApi, on, renderScreen } from '@/test/render';
import SignWaiver from '@/app/waiver';

const active = { id: 'w-1', version: 1, title: 'Gym rules', body: 'Train safely.', requiresResign: false, publishedAt: '2026-12-01T10:00:00Z' };
const me = { id: 'u-1', email: 'ana@example.com', emailConfirmed: true, firstName: 'Ana', lastName: 'Petrova', phoneNumber: '+38970111222', dateOfBirth: '2011-01-01', gender: 'Female', emergencyContactName: 'Marko', emergencyContactPhone: '+38970999888', preferredLanguage: 'en', photoUrl: null, isPlatformAdmin: false };

/** Draws a short line on the pad, like a finger would. */
async function draw(label: string) {
  const pad = screen.getByLabelText(label);
  await fireEvent(pad, 'layout', { nativeEvent: { layout: { width: 320, height: 160 } } });
  await fireEvent(pad, 'responderGrant', { nativeEvent: { locationX: 10, locationY: 20, touches: [], changedTouches: [] }, touchHistory: { touchBank: [] } });
  await fireEvent(pad, 'responderMove', { nativeEvent: { locationX: 80, locationY: 60, touches: [], changedTouches: [] }, touchHistory: { touchBank: [] } });
  await fireEvent(pad, 'responderRelease', { nativeEvent: { locationX: 80, locationY: 60, touches: [], changedTouches: [] }, touchHistory: { touchBank: [] } });
}

beforeAll(setupApi);
beforeEach(async () => {
  await i18n.changeLanguage('en');
  await AsyncStorage.setItem('liftarena.selectedGym', JSON.stringify({ id: 'g-1', slug: 'iron-peak', name: 'Iron Peak' }));
});
afterEach(() => jest.clearAllMocks());

describe('signing the waiver on the phone', () => {
  it('a minor needs their own and a guardian’s drawn signature; strokes go to the API as path data', async () => {
    let body: Record<string, unknown> = {};
    fakeApi(
      on('GET', '/api/v1/gyms/g-1/me/waiver', { status: 200, body: { needsSignature: true, isMinor: true, active, signed: null } }),
      on('GET', '/api/v1/me', { status: 200, body: me }),
      on('POST', '/api/v1/gyms/g-1/waiver/sign', (request) => {
        body = request.body as Record<string, unknown>;
        return { status: 201, body: {} };
      }),
    );
    await renderScreen(<SignWaiver />);

    expect(await screen.findByText('Train safely.')).toBeOnTheScreen();
    await fireEvent.press(screen.getByRole('checkbox'));
    await draw('Your signature');
    expect(screen.getByRole('button', { name: 'Sign' })).toBeDisabled(); // the guardian hasn't signed yet

    await fireEvent.changeText(screen.getByLabelText("Parent or guardian's full name"), 'Marko Petrov');
    await draw("Parent or guardian's signature");
    await fireEvent.press(screen.getByRole('button', { name: 'Sign' }));

    await waitFor(() => expect(router.back).toHaveBeenCalled());
    expect(body).toMatchObject({ templateId: 'w-1', signedName: 'Ana Petrova', guardianName: 'Marko Petrov' });
    expect((body.signature as { strokes: string[] }).strokes).toEqual(['M 10 20 L 80 60']);
    expect(body.signature).toMatchObject({ width: 320, height: 160 });
  });
});
