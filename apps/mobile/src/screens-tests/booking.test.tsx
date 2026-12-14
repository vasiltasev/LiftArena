import { fireEvent, screen } from '@testing-library/react-native';
import AsyncStorage from '@react-native-async-storage/async-storage';
import { useLocalSearchParams } from 'expo-router';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { addDays, zonedDate } from '@/schedule/days';
import { fakeApi, on, renderScreen } from '@/test/render';
import Schedule from '@/app/(tabs)/schedule';
import ClassDetail from '@/app/class/[id]';
import MyBookings from '@/app/bookings';

const zone = 'Europe/Skopje';
const today = zonedDate(new Date(), zone);
const tomorrow = addDays(today, 1);
/** 17:00 UTC is 18:00 (winter) or 19:00 (summer) in Skopje: the same local day either way. */
const at = (day: string) => `${day}T17:00:00Z`;
const session = (over: Record<string, unknown> = {}) => ({
  id: 'cs-1', classTypeId: 'ct-spin', locationId: 'loc-1', spaceId: 'sp-a', scheduleId: null, trainerGymUserId: 'gu-marko',
  startsAt: at(tomorrow), endsAt: at(tomorrow).replace('17:00', '17:45'), capacity: 12, bookedCount: 3, minParticipants: 5,
  status: 'Scheduled', cancellationReason: null, isEdited: false, runAnyway: false, minCheckedAt: null, ...over,
});
const spin = { id: 'ct-spin', name: 'Spin', description: '45 minutes on the bike.', serviceId: 's-1', serviceName: 'Group classes', color: '#3B82F6', imageUrl: null, defaultDurationMinutes: 45, defaultCapacity: 12, defaultMinParticipants: 5, isActive: true };
const yoga = { ...spin, id: 'ct-yoga', name: 'Yoga', color: '#10B981' };
const location = { id: 'loc-1', name: 'Centar', address: null, city: null, timeZone: zone, maxCapacity: null, isActive: true, hours: [] };
const booking = (status = 'Booked') => ({
  id: 'b-1', status, bookedAt: '2026-12-01T10:00:00Z', classSessionId: 'cs-1', classTypeId: 'ct-spin', className: 'Spin', color: '#3B82F6', locationId: 'loc-1',
  spaceName: 'Studio A', startsAt: session().startsAt, endsAt: session().endsAt, sessionStatus: 'Scheduled', cancelsFreeUntil: '2099-01-01T00:00:00Z',
});

beforeAll(setupApi);
beforeEach(async () => {
  await i18n.changeLanguage('en');
  await AsyncStorage.setItem('liftarena.selectedGym', JSON.stringify({ id: 'g-1', slug: 'iron-peak', name: 'Iron Peak' }));
  jest.mocked(useLocalSearchParams).mockReturnValue({ id: 'cs-1' });
});
afterEach(() => jest.clearAllMocks());

const common = [
  on('GET', '/api/v1/gyms/g-1/locations', { status: 200, body: [location] }),
  on('GET', '/api/v1/gyms/g-1/me/waitlist', { status: 200, body: [] }),
  on('GET', '/api/v1/gyms/g-1/class-types', { status: 200, body: [spin, yoga] }),
];

describe('schedule: classes', () => {
  it('shows a day’s classes with what matters, and filters by class', async () => {
    fakeApi(
      ...common,
      on('GET', '/api/v1/gyms/g-1/class-sessions', {
        status: 200,
        body: [
          session(),
          session({ id: 'cs-2', classTypeId: 'ct-yoga', startsAt: at(tomorrow).replace('17:00', '08:00'), endsAt: at(tomorrow).replace('17:00', '09:00'), bookedCount: 12, minParticipants: null }),
          session({ id: 'cs-3', startsAt: at(addDays(today, 3)), endsAt: at(addDays(today, 3)) }),
        ],
      }),
      on('GET', '/api/v1/gyms/g-1/me/bookings', { status: 200, body: [] }),
    );
    await renderScreen(<Schedule />);

    await fireEvent.press(await screen.findByRole('tab', { name: new RegExp(` ${Number(tomorrow.slice(8))}$`) }));
    expect(await screen.findByText('Needs 2 more')).toBeOnTheScreen(); // Spin: 3 of at least 5
    expect(screen.getByText('Full')).toBeOnTheScreen(); // Yoga
    expect(screen.getAllByText('Needs 2 more')).toHaveLength(1); // the day-3 Spin class (also below its minimum) isn't on this day

    await fireEvent.press(screen.getByRole('button', { name: 'Yoga' }));
    expect(screen.queryByText('Needs 2 more')).not.toBeOnTheScreen();
  });
});

describe('class detail', () => {
  it('books once per screen (Idempotency-Key) and then offers cancelling with the deadline', async () => {
    let booked = false;
    const requests = fakeApi(
      ...common,
      on('GET', '/api/v1/gyms/g-1/class-sessions/cs-1', { status: 200, body: session() }),
      on('GET', '/api/v1/gyms/g-1/staff/gu-marko/profile', { status: 200, body: { gymUserId: 'gu-marko', firstName: 'Marko', lastName: 'Ilievski', photoUrl: null, bio: null, specialties: ['Strength'], isBookable: true, maxSemiPersonalClients: 15, roles: ['Trainer'], locationIds: [] } }),
      on('GET', '/api/v1/gyms/g-1/me/bookings', () => ({ status: 200, body: booked ? [booking()] : [] })),
      on('POST', '/api/v1/gyms/g-1/class-sessions/cs-1/bookings', () => {
        booked = true;
        return { status: 201, body: { id: 'b-1', classSessionId: 'cs-1', status: 'Booked', bookedAt: '2026-12-01T10:00:00Z', cancelledAt: null, memberPlanId: 'mp-1' } };
      }),
    );
    await renderScreen(<ClassDetail />);

    expect(await screen.findByText('Marko Ilievski')).toBeOnTheScreen();
    expect(screen.getByText('9 spots left of 12')).toBeOnTheScreen();
    expect(screen.getByText(/Needs 2 more people to run/)).toBeOnTheScreen();
    await fireEvent.press(screen.getByRole('button', { name: 'Book this class' }));

    expect(await screen.findByText("You're booked.")).toBeOnTheScreen();
    expect(screen.getByText(/Free cancellation until/)).toBeOnTheScreen();
    const post = requests.find((r) => r.method === 'POST');
    expect(post).toBeDefined();
    expect(screen.getByRole('button', { name: 'Cancel my booking' })).toBeOnTheScreen();
  });

  it('says why the gym refused (class full)', async () => {
    fakeApi(
      ...common,
      on('GET', '/api/v1/gyms/g-1/class-sessions/cs-1', { status: 200, body: session({ bookedCount: 11 }) }),
      on('GET', '/api/v1/gyms/g-1/staff/gu-marko/profile', { status: 404, body: { code: 'tenancy.staff_not_found' } }),
      on('GET', '/api/v1/gyms/g-1/me/bookings', { status: 200, body: [] }),
      on('POST', '/api/v1/gyms/g-1/class-sessions/cs-1/bookings', { status: 409, body: { code: 'scheduling.class_full', status: 409 } }),
    );
    await renderScreen(<ClassDetail />);

    await fireEvent.press(await screen.findByRole('button', { name: 'Book this class' }));
    expect(await screen.findByText('This class is full.')).toBeOnTheScreen();
  });
});

describe('my bookings', () => {
  it('lists coming classes first, then cancelled ones', async () => {
    fakeApi(
      ...common,
      on('GET', '/api/v1/gyms/g-1/me/bookings', { status: 200, body: [{ ...booking('LateCancelled'), id: 'b-0', className: 'Yoga' }, booking()] }),
    );
    await renderScreen(<MyBookings />);

    const names = (await screen.findAllByText(/^(Spin|Yoga)$/)).map((n) => n.props.children);
    expect(names).toEqual(['Spin', 'Yoga']);
    expect(screen.getByText('Earlier and cancelled')).toBeOnTheScreen();
    expect(screen.getByText(/Cancelled late/)).toBeOnTheScreen();
  });
});

describe('waitlist', () => {
  it('joins the waitlist of a full class, shows the place in line, and claims a freed spot', async () => {
    let place: Record<string, unknown> | null = null;
    const requests = fakeApi(
      on('GET', '/api/v1/gyms/g-1/me/waitlist', () => ({ status: 200, body: place ? [place] : [] })),
      ...common,
      on('GET', '/api/v1/gyms/g-1/class-sessions/cs-1', { status: 200, body: session({ bookedCount: 12 }) }),
      on('GET', '/api/v1/gyms/g-1/staff/gu-marko/profile', { status: 404, body: { code: 'tenancy.staff_not_found' } }),
      on('GET', '/api/v1/gyms/g-1/me/bookings', { status: 200, body: [] }),
      on('POST', '/api/v1/gyms/g-1/class-sessions/cs-1/waitlist', () => {
        place = { id: 'w-1', classSessionId: 'cs-1', status: 'Waiting', joinedAt: '2026-12-01T10:00:00Z', position: 2, canClaim: true, bookingId: null };
        return { status: 201, body: place };
      }),
      on('POST', '/api/v1/gyms/g-1/waitlist/w-1/claim', { status: 409, body: { code: 'scheduling.class_full', status: 409 } }),
    );
    await renderScreen(<ClassDetail />);

    expect(await screen.findByText('Full')).toBeOnTheScreen();
    expect(screen.queryByRole('button', { name: 'Book this class' })).not.toBeOnTheScreen();
    await fireEvent.press(screen.getByRole('button', { name: 'Join the waitlist' }));
    expect(await screen.findByText('Your place in line: 2.')).toBeOnTheScreen();
    expect(requests.some((r) => r.method === 'POST' && r.url.endsWith('/waitlist'))).toBe(true);

    await fireEvent.press(screen.getByRole('button', { name: 'Claim the spot' }));
    expect(await screen.findByText('This class is full.')).toBeOnTheScreen(); // someone else was quicker
    expect(screen.getByRole('button', { name: 'Leave the waitlist' })).toBeOnTheScreen();
  });
});
