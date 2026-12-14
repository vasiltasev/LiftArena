import { fireEvent, screen, waitFor } from '@testing-library/react-native';
import AsyncStorage from '@react-native-async-storage/async-storage';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { fakeApi, on, renderScreen } from '@/test/render';
import StaffProfileScreen from '@/app/staff/profile';

const me = { gymId: 'g-1', gymUserId: 'gu-marko', roles: ['Trainer'], locationIds: ['loc-1'], permissions: ['Schedule.Read', 'Gym.Read'], gymReadOnly: false };
const profile = {
  gymUserId: 'gu-marko', firstName: 'Marko', lastName: 'Ilievski', photoUrl: null, bio: null, specialties: ['Strength'], isBookable: true,
  maxSemiPersonalClients: 15, roles: ['Trainer'], locationIds: ['loc-1'],
};
const location = (id: string, name: string) => ({ id, name, address: null, city: null, timeZone: 'Europe/Skopje', maxCapacity: null, isActive: true, hours: [] });
const pt = { id: 's-pt', name: 'Personal training', kind: 'Appointment', description: null, requiresApproval: true, durationMinutes: 60, requiresBooking: false, isActive: true };

beforeAll(setupApi);
beforeEach(async () => {
  await i18n.changeLanguage('en');
  await AsyncStorage.setItem('liftarena.selectedGym', JSON.stringify({ id: 'g-1', slug: 'iron-peak', name: 'Iron Peak' }));
});
afterEach(() => jest.clearAllMocks());

function staffApi(week: unknown[] = []) {
  return fakeApi(
    on('GET', '/api/v1/gyms/g-1/me', { status: 200, body: me }),
    on('GET', '/api/v1/gyms/g-1/staff/gu-marko/profile', { status: 200, body: profile }),
    on('PUT', '/api/v1/gyms/g-1/staff/gu-marko/profile', (r) => ({ status: 200, body: { ...profile, ...(r.body as object) } })),
    on('GET', '/api/v1/gyms/g-1/staff/gu-marko/services', { status: 200, body: [] }),
    on('PUT', '/api/v1/gyms/g-1/staff/gu-marko/services', { status: 200, body: [{ serviceId: 's-pt', name: 'Personal training', durationMinutes: 60, requiresApproval: true }] }),
    on('GET', '/api/v1/gyms/g-1/staff/gu-marko/availability', { status: 200, body: week }),
    on('PUT', '/api/v1/gyms/g-1/staff/gu-marko/availability', (r) => ({ status: 200, body: (r.body as { intervals: unknown[] }).intervals })),
    on('GET', '/api/v1/gyms/g-1/services', { status: 200, body: [pt] }),
    on('GET', '/api/v1/gyms/g-1/locations', { status: 200, body: [location('loc-1', 'Centar'), location('loc-2', 'Aerodrom')] }),
  );
}

describe('my staff profile', () => {
  it('saves my bio, specialties and whether members can book me', async () => {
    const requests = staffApi();
    await renderScreen(<StaffProfileScreen />);

    await fireEvent.changeText(await screen.findByLabelText('Bio'), 'Strength coach for 8 years.');
    await fireEvent.changeText(screen.getByLabelText('New specialty, e.g. Strength'), 'Rehab');
    await fireEvent.press(screen.getByRole('button', { name: 'Add' }));
    await fireEvent(screen.getByLabelText('Members can book this person'), 'valueChange', false);
    await fireEvent.press(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('Saved.')).toBeOnTheScreen();
    expect(requests.find((r) => r.method === 'PUT' && r.url.endsWith('/profile'))?.body).toEqual({
      bio: 'Strength coach for 8 years.', specialties: ['Strength', 'Rehab'], isBookable: false,
    });
  });

  it('turns on an appointment service I give', async () => {
    const requests = staffApi();
    await renderScreen(<StaffProfileScreen />);

    await fireEvent(await screen.findByLabelText('Personal training'), 'valueChange', true);
    expect(await screen.findByText('60 minutes · confirms each request')).toBeOnTheScreen();
    expect(requests.find((r) => r.method === 'PUT' && r.url.endsWith('/services'))?.body).toEqual({ serviceIds: ['s-pt'] });
  });

  it('adds hours to my week at my own location and saves the whole week', async () => {
    const requests = staffApi([{ locationId: 'loc-1', dayOfWeek: 'Tuesday', startTimeLocal: '16:00', endTimeLocal: '20:00', validFrom: null, validUntil: null }]);
    await renderScreen(<StaffProfileScreen />);

    expect(await screen.findByText('Tuesday 16:00–20:00')).toBeOnTheScreen(); // one location: no location name
    await fireEvent.press(screen.getByRole('button', { name: 'Add hours' }));
    await fireEvent.changeText(screen.getByLabelText('From'), '7:00');
    expect(screen.getByText('Each time must end after it starts, on the same day (HH:mm).')).toBeOnTheScreen();
    await fireEvent.changeText(screen.getByLabelText('From'), '07:00');
    await fireEvent.changeText(screen.getByLabelText('To'), '12:00');
    await fireEvent.press(screen.getByRole('button', { name: 'Add to my week' }));
    await fireEvent.press(screen.getByRole('button', { name: 'Save hours' }));

    // The row is on screen before saving too; wait until the saved week replaced the editor (no unsaved changes left).
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Save hours' })).not.toBeOnTheScreen());
    expect(screen.getByText('Monday 07:00–12:00')).toBeOnTheScreen();
    expect(requests.find((r) => r.method === 'PUT' && r.url.endsWith('/availability'))?.body).toEqual({
      intervals: [
        { locationId: 'loc-1', dayOfWeek: 'Monday', startTimeLocal: '07:00', endTimeLocal: '12:00', validFrom: null, validUntil: null },
        { locationId: 'loc-1', dayOfWeek: 'Tuesday', startTimeLocal: '16:00', endTimeLocal: '20:00', validFrom: null, validUntil: null },
      ],
    });
  });
});
