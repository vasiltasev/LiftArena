import { fireEvent, screen } from '@testing-library/react-native';
import AsyncStorage from '@react-native-async-storage/async-storage';
import { router } from 'expo-router';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { fakeApi, on, renderScreen } from '@/test/render';
import MyMembers from '@/app/(tabs)/members';
import Profile from '@/app/(tabs)/profile';
import Today from '@/app/(tabs)/today';
import { TrainerHours } from '@/staff/TrainerHours';

const location = { id: 'loc-1', name: 'Centar', address: null, city: null, timeZone: 'Europe/Skopje', maxCapacity: null, isActive: true, hours: [] };
const user = { id: 'u-1', email: 'marko@example.com', emailConfirmed: true, firstName: 'Marko', lastName: 'Ilievski', phoneNumber: '+38970111222', dateOfBirth: '1990-01-01', gender: 'Male', emergencyContactName: null, emergencyContactPhone: null, preferredLanguage: 'en', photoUrl: null, isPlatformAdmin: false };
const access = (roles: string[]) => on('GET', '/api/v1/gyms/g-1/me', { status: 200, body: { gymId: 'g-1', gymUserId: 'gu-marko', roles, locationIds: ['loc-1'], permissions: [], gymReadOnly: false } });
const later = (minutes: number) => new Date(Date.now() + minutes * 60_000).toISOString();

beforeAll(setupApi);
beforeEach(async () => {
  await i18n.changeLanguage('en');
  await AsyncStorage.clear();
  await AsyncStorage.setItem('liftarena.selectedGym', JSON.stringify({ id: 'g-1', slug: 'iron-peak', name: 'Iron Peak' }));
});

describe('staff tabs', () => {
  it('a trainer who also trains here switches views in Profile, and the choice is remembered', async () => {
    fakeApi(access(['Trainer', 'Member']), on('GET', '/api/v1/me', { status: 200, body: user }));
    await renderScreen(<Profile />);

    expect(await screen.findByRole('radio', { name: 'Staff', selected: true })).toBeOnTheScreen();
    await fireEvent.press(screen.getByRole('radio', { name: 'Member' }));
    expect(await screen.findByRole('radio', { name: 'Member', selected: true })).toBeOnTheScreen();
    expect(await AsyncStorage.getItem('liftarena.view.g-1')).toBe('member');
  });

  it('people with one role never see the switch', async () => {
    fakeApi(access(['Trainer']), on('GET', '/api/v1/me', { status: 200, body: user }));
    await renderScreen(<Profile />);

    expect(await screen.findByText('Marko Ilievski')).toBeOnTheScreen();
    expect(screen.queryByText('View')).toBeNull();
  });

  it('My members puts people in the gym first and lists every assignment', async () => {
    fakeApi(
      on('GET', '/api/v1/gyms/g-1/locations', { status: 200, body: [location] }),
      on('GET', '/api/v1/gyms/g-1/trainers/me/members', {
        status: 200,
        body: [
          { gymUserId: 'gu-bojan', firstName: 'Bojan', lastName: 'Trajkovski', photoUrl: null, type: 'SemiPersonal', planName: 'Monthly with trainer', inGymSince: later(-20),
            assignments: [{ type: 'SemiPersonal', planName: 'Monthly with trainer' }] },
          { gymUserId: 'gu-ana', firstName: 'Ana', lastName: 'Petrovska', photoUrl: null, type: 'Personal', planName: null, inGymSince: null,
            assignments: [{ type: 'Personal', planName: null }, { type: 'SemiPersonal', planName: 'Monthly with trainer' }] },
        ],
      }),
    );
    await renderScreen(<MyMembers />);

    expect(await screen.findByText('In the gym now (1)')).toBeOnTheScreen();
    expect(screen.getByText('Semi-personal · Monthly with trainer')).toBeOnTheScreen();
    expect(screen.getByText('All your members')).toBeOnTheScreen();
    expect(screen.getByText('Personal training + Semi-personal · Monthly with trainer')).toBeOnTheScreen(); // every current assignment
  });

  it("Today lists the classes I teach and today's appointments", async () => {
    // Within today whenever the test runs (an hour from now is tomorrow after 23:00).
    const midnight = new Date();
    midnight.setHours(24, 0, 0, 0);
    const soon = later(Math.max(1, Math.min(60, Math.floor((midnight.getTime() - Date.now()) / 60_000) - 3)));
    fakeApi(
      access(['Trainer']),
      on('GET', '/api/v1/gyms/g-1/locations', { status: 200, body: [location] }),
      on('GET', '/api/v1/gyms/g-1/class-types', { status: 200, body: [{ id: 'ct-spin', name: 'Spin', color: '#3B82F6' }] }),
      on('GET', '/api/v1/gyms/g-1/me/time-clock', { status: 200, body: { clockedIn: false, clockedInSince: null, locationId: null, needsReview: 1 } }),
      on('GET', '/api/v1/gyms/g-1/class-sessions', {
        status: 200,
        body: [{ id: 'cs-1', classTypeId: 'ct-spin', locationId: 'loc-1', spaceId: 'sp', scheduleId: null, trainerGymUserId: 'gu-marko', startsAt: soon, endsAt: later(105), capacity: 12, bookedCount: 7, minParticipants: null, status: 'Scheduled', cancellationReason: null, isEdited: false, runAnyway: false, minCheckedAt: null }],
      }),
      on('GET', '/api/v1/gyms/g-1/appointments', {
        status: 200,
        body: [
          { id: 'ap-1', serviceId: 's-pt', serviceName: 'Personal training', locationId: 'loc-1', providerGymUserId: 'gu-marko', memberGymUserId: 'gu-ana', otherFirstName: 'Ana', otherLastName: 'Petrovska', startsAt: soon, endsAt: later(120), status: 'Confirmed', notes: null, respondBy: null, cancellationReason: null, cancelsFreeUntil: soon },
          { id: 'ap-2', serviceId: 's-pt', serviceName: 'Personal training', locationId: 'loc-1', providerGymUserId: 'gu-marko', memberGymUserId: 'gu-sara', otherFirstName: 'Sara', otherLastName: 'Nikolova', startsAt: soon, endsAt: later(120), status: 'Requested', notes: null, respondBy: soon, cancellationReason: null, cancelsFreeUntil: soon },
        ],
      }),
    );
    await renderScreen(<Today />);

    expect(await screen.findByText('7 of 12 booked')).toBeOnTheScreen();
    expect(screen.getByText('1 earlier day was left open: your manager will correct it.')).toBeOnTheScreen();
    await fireEvent.press(screen.getByRole('button', { name: /^Clock in/ }));
    expect(router.push).toHaveBeenCalledWith({ pathname: '/check-in', params: { mode: 'clock' } });
    expect(await screen.findByText('Ana Petrovska')).toBeOnTheScreen();
    expect(screen.queryByText('Sara Nikolova')).toBeNull(); // requests live in the Requests tab
  });

  it("a semi-personal member sees their trainer's hours", async () => {
    fakeApi(
      on('GET', '/api/v1/gyms/g-1/staff/gu-marko/availability', {
        status: 200,
        body: [
          { locationId: 'loc-1', dayOfWeek: 'Monday', startTimeLocal: '16:00', endTimeLocal: '20:00' },
          { locationId: 'loc-1', dayOfWeek: 'Monday', startTimeLocal: '07:00', endTimeLocal: '10:00' },
          { locationId: 'loc-1', dayOfWeek: 'Wednesday', startTimeLocal: '16:00', endTimeLocal: '20:00', validUntil: '2020-01-01' },
        ],
      }),
    );
    await renderScreen(<TrainerHours trainerGymUserId="gu-marko" />);

    expect(await screen.findByText('Your trainer is in:')).toBeOnTheScreen();
    expect(screen.getByText('Mon 07:00–10:00, 16:00–20:00')).toBeOnTheScreen();
    expect(screen.queryByText(/^Wed/)).toBeNull(); // ended
  });
});
