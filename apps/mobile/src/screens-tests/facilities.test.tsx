import { fireEvent, screen } from '@testing-library/react-native';
import AsyncStorage from '@react-native-async-storage/async-storage';
import { useLocalSearchParams } from 'expo-router';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { fakeApi, on, renderScreen } from '@/test/render';
import Facility from '@/app/facility/[id]';

const location = { id: 'loc-1', name: 'Centar', address: null, city: null, timeZone: 'Europe/Skopje', maxCapacity: null, isActive: true, hours: [] };
const sauna = { spaceId: 'sp-sauna', name: 'Sauna', locationId: 'loc-1', serviceId: 's-sauna', serviceName: 'Sauna', requiresBooking: true, slotMinutes: 60, slotCapacity: 4 };
const later = (hours: number) => new Date(Date.now() + hours * 3_600_000).toISOString();
const slotA = { startsAt: later(3), endsAt: later(4), capacity: 4 };
const slotB = { startsAt: later(5), endsAt: later(6), capacity: 4 };

beforeAll(setupApi);
beforeEach(async () => {
  await i18n.changeLanguage('en');
  await AsyncStorage.setItem('liftarena.selectedGym', JSON.stringify({ id: 'g-1', slug: 'iron-peak', name: 'Iron Peak' }));
  jest.mocked(useLocalSearchParams).mockReturnValue({ id: 'sp-sauna' });
});
afterEach(() => jest.clearAllMocks());

describe('facility booking', () => {
  it('shows places left, books a time, and lists it as mine', async () => {
    let booked: unknown = null;
    fakeApi(
      on('GET', '/api/v1/gyms/g-1/facilities', { status: 200, body: [sauna] }),
      on('GET', '/api/v1/gyms/g-1/locations', { status: 200, body: [location] }),
      on('GET', '/api/v1/gyms/g-1/spaces/sp-sauna/slots', () => ({
        status: 200,
        body: [{ ...slotA, booked: booked ? 2 : 1, bookedByMe: Boolean(booked) }, { ...slotB, booked: 4, bookedByMe: false }],
      })),
      on('GET', '/api/v1/gyms/g-1/me/facility-bookings', () => ({
        status: 200,
        body: booked
          ? [{ id: 'fb-1', spaceId: 'sp-sauna', spaceName: 'Sauna', locationId: 'loc-1', gymUserId: 'gu-ana', firstName: '', lastName: '', ...slotA, status: 'Booked', cancelsFreeUntil: slotA.startsAt }]
          : [],
      })),
      on('POST', '/api/v1/gyms/g-1/spaces/sp-sauna/bookings', (r) => {
        booked = r.body;
        return { status: 201, body: {} };
      }),
    );
    await renderScreen(<Facility />);

    expect(await screen.findByText('3 places left')).toBeOnTheScreen();
    expect(screen.getByText('Full')).toBeOnTheScreen();
    const time = (iso: string) => new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', timeZone: 'Europe/Skopje' }).format(new Date(iso));
    await fireEvent.press(screen.getByRole('button', { name: `Book ${time(slotA.startsAt)}–${time(slotA.endsAt)}` }));

    expect(await screen.findByText('Booked: see you then')).toBeOnTheScreen();
    expect(booked).toEqual({ startsAt: slotA.startsAt });
    expect(screen.getByText('Your bookings')).toBeOnTheScreen();
  });
});
