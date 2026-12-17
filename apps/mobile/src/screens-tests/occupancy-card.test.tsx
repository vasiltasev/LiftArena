import { screen } from '@testing-library/react-native';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { OccupancyCard } from '@/components/OccupancyCard';
import { fakeApi, on, renderScreen } from '@/test/render';

const locations = [
  { id: 'l-1', name: 'Centar', address: null, city: null, timeZone: 'Europe/Skopje', hours: [] },
  { id: 'l-2', name: 'Aerodrom', address: null, city: null, timeZone: 'Europe/Skopje', hours: [] },
];

beforeAll(setupApi);
beforeEach(async () => i18n.changeLanguage('en'));

describe('occupancy card', () => {
  it('shows how many people are in at each location', async () => {
    fakeApi(on('GET', '/api/v1/gyms/g-1/occupancy', { status: 200, body: { shown: true, locations: [
      { locationId: 'l-1', peopleIn: 42, windowMinutes: 120 },
      { locationId: 'l-2', peopleIn: 1, windowMinutes: 120 },
    ] } }));
    await renderScreen(<OccupancyCard gymId="g-1" locations={locations} />);

    expect(await screen.findByText('Centar · ~42 people in now')).toBeOnTheScreen();
    expect(screen.getByText('Aerodrom · ~1 person in now')).toBeOnTheScreen();
  });

  it('shows nothing when the gym hides it from members', async () => {
    fakeApi(on('GET', '/api/v1/gyms/g-1/occupancy', { status: 200, body: { shown: false, locations: [] } }));
    await renderScreen(<OccupancyCard gymId="g-1" locations={locations} />);
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(screen.queryByText(/in now/)).not.toBeOnTheScreen();
  });
});
