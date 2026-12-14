import { fireEvent, screen } from '@testing-library/react-native';
import AsyncStorage from '@react-native-async-storage/async-storage';
import { useLocalSearchParams } from 'expo-router';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { fakeApi, on, renderScreen } from '@/test/render';
import MyClasses from '@/app/staff/classes';
import Roster from '@/app/staff/roster/[id]';

const started = new Date(Date.now() - 10 * 60_000).toISOString();
const ends = new Date(Date.now() + 35 * 60_000).toISOString();
const session = { id: 'cs-1', classTypeId: 'ct-spin', locationId: 'loc-1', spaceId: 'sp-a', scheduleId: null, trainerGymUserId: 'gu-marko', startsAt: started, endsAt: ends, capacity: 12, bookedCount: 2, minParticipants: null, status: 'Scheduled', cancellationReason: null, isEdited: false, runAnyway: false, minCheckedAt: null };
const spin = { id: 'ct-spin', name: 'Spin', description: null, serviceId: 's-1', serviceName: 'Group classes', color: '#3B82F6', imageUrl: null, defaultDurationMinutes: 45, defaultCapacity: 12, defaultMinParticipants: null, isActive: true };
const location = { id: 'loc-1', name: 'Centar', address: null, city: null, timeZone: 'Europe/Skopje', maxCapacity: null, isActive: true, hours: [] };

beforeAll(setupApi);
beforeEach(async () => {
  await i18n.changeLanguage('en');
  await AsyncStorage.setItem('liftarena.selectedGym', JSON.stringify({ id: 'g-1', slug: 'iron-peak', name: 'Iron Peak' }));
  jest.mocked(useLocalSearchParams).mockReturnValue({ id: 'cs-1' });
});
afterEach(() => jest.clearAllMocks());

describe('trainer roster', () => {
  it('lists only my classes', async () => {
    const requests = fakeApi(
      on('GET', '/api/v1/gyms/g-1/me', { status: 200, body: { gymId: 'g-1', gymUserId: 'gu-marko', roles: ['Trainer'], locationIds: ['loc-1'], permissions: [], gymReadOnly: false } }),
      on('GET', '/api/v1/gyms/g-1/locations', { status: 200, body: [location] }),
      on('GET', '/api/v1/gyms/g-1/class-types', { status: 200, body: [spin] }),
      on('GET', '/api/v1/gyms/g-1/class-sessions', { status: 200, body: [session] }),
    );
    await renderScreen(<MyClasses />);

    expect(await screen.findByText('2 of 12 booked')).toBeOnTheScreen();
    expect(requests.find((r) => r.url.includes('/class-sessions'))?.url).toContain('trainerGymUserId=gu-marko');
  });

  it('marks who came; people who checked in are already marked', async () => {
    let marked: unknown = null;
    fakeApi(
      on('GET', '/api/v1/gyms/g-1/class-types', { status: 200, body: [spin] }),
      on('GET', '/api/v1/gyms/g-1/class-sessions/cs-1', { status: 200, body: session }),
      on('GET', '/api/v1/gyms/g-1/class-sessions/cs-1/bookings', () => ({
        status: 200,
        body: [
          { bookingId: 'b-1', gymUserId: 'gu-1', firstName: 'Ana', lastName: 'Petrovska', status: marked ? 'NoShow' : 'Booked', bookedAt: started },
          { bookingId: 'b-2', gymUserId: 'gu-2', firstName: 'Bojan', lastName: 'Trajkovski', status: 'Attended', bookedAt: started },
        ],
      })),
      on('POST', '/api/v1/gyms/g-1/bookings/b-1/attendance', (r) => {
        marked = r.body;
        return { status: 200, body: { id: 'b-1', classSessionId: 'cs-1', status: 'NoShow', bookedAt: started, cancelledAt: null, memberPlanId: null } };
      }),
    );
    await renderScreen(<Roster />);

    expect(await screen.findByRole('button', { name: 'Came: Bojan Trajkovski' })).toBeDisabled();
    await fireEvent.press(screen.getByRole('button', { name: 'No-show: Ana Petrovska' }));
    expect(await screen.findByRole('button', { name: 'No-show: Ana Petrovska', selected: true })).toBeOnTheScreen();
    expect(marked).toEqual({ attended: false });
  });

  it('lets the trainer run a small class anyway', async () => {
    let ran = false;
    const later = { ...session, startsAt: new Date(Date.now() + 26 * 3_600_000).toISOString(), endsAt: new Date(Date.now() + 27 * 3_600_000).toISOString(), minParticipants: 4, bookedCount: 1 };
    fakeApi(
      on('GET', '/api/v1/gyms/g-1/class-types', { status: 200, body: [spin] }),
      on('GET', '/api/v1/gyms/g-1/class-sessions/cs-1', { status: 200, body: later }),
      on('GET', '/api/v1/gyms/g-1/class-sessions/cs-1/bookings', { status: 200, body: [] }),
      on('POST', '/api/v1/gyms/g-1/class-sessions/cs-1/run-anyway', () => {
        ran = true;
        return { status: 200, body: { ...later, runAnyway: true } };
      }),
    );
    await renderScreen(<Roster />);

    expect(await screen.findByText(/Needs 3 more bookings to reach the minimum/)).toBeOnTheScreen();
    await fireEvent.press(screen.getByRole('button', { name: 'Run anyway' }));
    expect(await screen.findByText('Runs even if fewer than the minimum book.')).toBeOnTheScreen();
    expect(ran).toBe(true);
  });
});
