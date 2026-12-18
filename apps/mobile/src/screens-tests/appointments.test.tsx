import { fireEvent, screen } from '@testing-library/react-native';
import AsyncStorage from '@react-native-async-storage/async-storage';
import { useLocalSearchParams } from 'expo-router';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { fakeApi, on, renderScreen } from '@/test/render';
import BookAppointment from '@/app/appointment/book';
import ProviderAppointments from '@/app/staff/appointments';

const location = { id: 'loc-1', name: 'Centar', address: null, city: null, timeZone: 'Europe/Skopje', maxCapacity: null, isActive: true, hours: [] };
const later = (hours: number) => new Date(Date.now() + hours * 3_600_000).toISOString();
const slotA = { locationId: 'loc-1', startsAt: later(26), endsAt: later(27) };
const appointment = (status: string, startsAt = slotA.startsAt) => ({
  id: 'ap-1', serviceId: 's-pt', serviceName: 'Personal training', locationId: 'loc-1', providerGymUserId: 'gu-marko', memberGymUserId: 'gu-ana',
  otherFirstName: 'Ana', otherLastName: 'Petrovska', startsAt, endsAt: later(27), status, notes: 'Knee rehab', respondBy: startsAt, cancellationReason: null, cancelsFreeUntil: startsAt,
});

beforeAll(setupApi);
beforeEach(async () => {
  await i18n.changeLanguage('en');
  await AsyncStorage.setItem('liftarena.selectedGym', JSON.stringify({ id: 'g-1', slug: 'iron-peak', name: 'Iron Peak' }));
  jest.mocked(useLocalSearchParams).mockReturnValue({ serviceId: 's-pt' });
});
afterEach(() => jest.clearAllMocks());

describe('appointments', () => {
  it('a member picks a free time and sends a request with a note', async () => {
    const posts: unknown[] = [];
    fakeApi(
      on('GET', '/api/v1/gyms/g-1/appointment-services', { status: 200, body: [{ serviceId: 's-pt', name: 'Personal training', durationMinutes: 60, requiresApproval: true }] }),
      on('GET', '/api/v1/gyms/g-1/services/s-pt/providers', { status: 200, body: [{ gymUserId: 'gu-marko', firstName: 'Marko', lastName: 'Ilievski', photoUrl: null, bio: null, specialties: [] }] }),
      on('GET', '/api/v1/gyms/g-1/locations', { status: 200, body: [location] }),
      on('GET', '/api/v1/gyms/g-1/providers/gu-marko/slots', { status: 200, body: [slotA] }),
      on('POST', '/api/v1/gyms/g-1/appointments', (r) => {
        posts.push(r.body);
        return { status: 201, body: appointment('Requested') };
      }),
    );
    await renderScreen(<BookAppointment />);

    const time = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', timeZone: 'Europe/Skopje' }).format(new Date(slotA.startsAt));
    const day = new Intl.DateTimeFormat('en-GB', { weekday: 'short', timeZone: 'UTC' }).format(new Date(`${new Date(slotA.startsAt).toISOString().slice(0, 10)}T00:00:00Z`));
    await fireEvent.press(await screen.findByRole('tab', { name: new RegExp(`^${day} `) }));
    await fireEvent.press(await screen.findByRole('button', { name: time }));
    await fireEvent.changeText(screen.getByLabelText('Note for the provider (optional)'), 'Knee rehab');
    await fireEvent.press(screen.getByRole('button', { name: `Request ${time}` }));

    expect(await screen.findByText("Request sent. You'll see here when it's confirmed.")).toBeOnTheScreen();
    expect(posts).toHaveLength(1);
    expect(posts[0]).toEqual({ serviceId: 's-pt', providerGymUserId: 'gu-marko', startsAt: slotA.startsAt, notes: 'Knee rehab' });
  });

  it('a member repeats a time weekly: taken weeks are skipped and a plan that runs short is flagged', async () => {
    let requested: unknown = null;
    const week = (n: number) => new Date(Date.parse(slotA.startsAt) + n * 7 * 86_400_000).toISOString();
    fakeApi(
      on('GET', '/api/v1/gyms/g-1/appointment-services', { status: 200, body: [{ serviceId: 's-pt', name: 'Personal training', durationMinutes: 60, requiresApproval: true }] }),
      on('GET', '/api/v1/gyms/g-1/services/s-pt/providers', { status: 200, body: [{ gymUserId: 'gu-marko', firstName: 'Marko', lastName: 'Ilievski', photoUrl: null, bio: null, specialties: [] }] }),
      on('GET', '/api/v1/gyms/g-1/locations', { status: 200, body: [location] }),
      on('GET', '/api/v1/gyms/g-1/providers/gu-marko/slots', { status: 200, body: [slotA] }),
      on('POST', '/api/v1/gyms/g-1/appointment-series/preview', {
        status: 200,
        body: { dates: [{ startsAt: week(0), free: true }, { startsAt: week(1), free: false }, { startsAt: week(2), free: true }, { startsAt: week(3), free: true }], remaining: 2 },
      }),
      on('POST', '/api/v1/gyms/g-1/appointment-series', (r) => {
        requested = r.body;
        return { status: 201, body: { id: 'ser-1', appointments: [appointment('Requested'), appointment('Requested')], skipped: [{ startsAt: week(3), code: 'scheduling.not_covered' }] } };
      }),
    );
    await renderScreen(<BookAppointment />);

    const time = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', timeZone: 'Europe/Skopje' }).format(new Date(slotA.startsAt));
    const day = new Intl.DateTimeFormat('en-GB', { weekday: 'short', timeZone: 'UTC' }).format(new Date(`${new Date(slotA.startsAt).toISOString().slice(0, 10)}T00:00:00Z`));
    await fireEvent.press(await screen.findByRole('tab', { name: new RegExp(`^${day} `) }));
    await fireEvent.press(await screen.findByRole('button', { name: time }));
    await fireEvent.press(screen.getByRole('button', { name: 'Repeat weekly' }));

    expect(await screen.findByText(/taken, skipped/)).toBeOnTheScreen();
    expect(screen.getByText("Your plan has 2 left for 3 dates: the last ones won't be booked.")).toBeOnTheScreen();
    await fireEvent.press(screen.getByRole('button', { name: 'Request 3 appointments' }));
    expect(await screen.findByText("Requested 2 appointments. You'll hear back once.")).toBeOnTheScreen();
    expect(screen.getByText("1 date couldn't be booked.")).toBeOnTheScreen();
    expect(requested).toEqual({ serviceId: 's-pt', providerGymUserId: 'gu-marko', dates: [week(0), week(2), week(3)], notes: null });
  });

  it('a member moves a taken week to another free time that day', async () => {
    let requested: unknown = null;
    const week = (n: number) => new Date(Date.parse(slotA.startsAt) + n * 7 * 86_400_000).toISOString();
    const other = new Date(Date.parse(week(1)) - 2 * 3_600_000).toISOString(); // two hours earlier that day
    fakeApi(
      on('GET', '/api/v1/gyms/g-1/appointment-services', { status: 200, body: [{ serviceId: 's-pt', name: 'Personal training', durationMinutes: 60, requiresApproval: true }] }),
      on('GET', '/api/v1/gyms/g-1/services/s-pt/providers', { status: 200, body: [{ gymUserId: 'gu-marko', firstName: 'Marko', lastName: 'Ilievski', photoUrl: null, bio: null, specialties: [] }] }),
      on('GET', '/api/v1/gyms/g-1/locations', { status: 200, body: [location] }),
      on('GET', '/api/v1/gyms/g-1/providers/gu-marko/slots', (r) =>
        r.url.includes('series=true') ? { status: 200, body: [{ locationId: 'loc-1', startsAt: other, endsAt: week(1) }, { locationId: 'loc-1', startsAt: week(1), endsAt: week(1) }] } : { status: 200, body: [slotA] },
      ),
      on('POST', '/api/v1/gyms/g-1/appointment-series/preview', {
        status: 200,
        body: { dates: [{ startsAt: week(0), free: true }, { startsAt: week(1), free: false }, { startsAt: week(2), free: true }], remaining: 10 },
      }),
      on('POST', '/api/v1/gyms/g-1/appointment-series', (r) => {
        requested = r.body;
        return { status: 201, body: { id: 'ser-1', appointments: [appointment('Requested'), appointment('Requested'), appointment('Requested')], skipped: [] } };
      }),
    );
    await renderScreen(<BookAppointment />);

    const time = (iso: string) => new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', timeZone: 'Europe/Skopje' }).format(new Date(iso));
    const day = new Intl.DateTimeFormat('en-GB', { weekday: 'short', timeZone: 'UTC' }).format(new Date(`${new Date(slotA.startsAt).toISOString().slice(0, 10)}T00:00:00Z`));
    await fireEvent.press(await screen.findByRole('tab', { name: new RegExp(`^${day} `) }));
    await fireEvent.press(await screen.findByRole('button', { name: time(slotA.startsAt) }));
    await fireEvent.press(screen.getByRole('button', { name: 'Repeat weekly' }));
    expect(await screen.findByRole('button', { name: 'Request 2 appointments' })).toBeOnTheScreen();

    await fireEvent.press(screen.getByRole('button', { name: 'Other time' }));
    expect(screen.queryByRole('button', { name: new RegExp(`Move to .* ${time(week(1))}$`) })).toBeNull(); // the taken time itself isn't offered
    await fireEvent.press(await screen.findByRole('button', { name: new RegExp(`Move to .* ${time(other)}$`) }));
    expect(screen.getByText(new RegExp(`^Moved to .* ${time(other)}$`))).toBeOnTheScreen();
    await fireEvent.press(screen.getByRole('button', { name: 'Request 3 appointments' }));
    expect(await screen.findByText("Requested 3 appointments. You'll hear back once.")).toBeOnTheScreen();
    expect(requested).toEqual({ serviceId: 's-pt', providerGymUserId: 'gu-marko', dates: [week(0), other, week(2)], notes: null });
  });

  it('a provider answers a request and marks a past one as held', async () => {
    let approved = false;
    let finished: unknown = null;
    const past = { ...appointment('Confirmed', later(-1)), id: 'ap-2', otherFirstName: 'Bojan', otherLastName: 'Trajkovski' };
    fakeApi(
      on('GET', '/api/v1/gyms/g-1/me', { status: 200, body: { gymId: 'g-1', gymUserId: 'gu-marko', roles: ['Trainer'], locationIds: ['loc-1'], permissions: [], gymReadOnly: false } }),
      on('GET', '/api/v1/gyms/g-1/locations', { status: 200, body: [location] }),
      on('GET', '/api/v1/gyms/g-1/appointments', () => ({ status: 200, body: [approved ? appointment('Confirmed') : appointment('Requested'), finished ? { ...past, status: 'Completed' } : past] })),
      on('POST', '/api/v1/gyms/g-1/appointments/ap-1/approve', () => {
        approved = true;
        return { status: 200, body: appointment('Confirmed') };
      }),
      on('POST', '/api/v1/gyms/g-1/appointments/ap-2/finish', (r) => {
        finished = r.body;
        return { status: 200, body: { ...past, status: 'Completed' } };
      }),
    );
    await renderScreen(<ProviderAppointments />);

    expect(await screen.findByText('1 request to answer')).toBeOnTheScreen();
    await fireEvent.press(screen.getByRole('button', { name: 'Approve: Ana Petrovska' }));
    expect(await screen.findByText('Confirmed')).toBeOnTheScreen();
    expect(approved).toBe(true);
    await fireEvent.press(screen.getByRole('button', { name: 'Held: Bojan Trajkovski' }));
    expect(await screen.findByRole('button', { name: 'Held: Bojan Trajkovski', selected: true })).toBeOnTheScreen();
    expect(finished).toEqual({ attended: true });
  });
});
