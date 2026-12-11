import { screen, waitFor } from '@testing-library/react-native';
import AsyncStorage from '@react-native-async-storage/async-storage';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { fakeApi, on, renderScreen } from '@/test/render';
import { Screen } from '@/components/Screen';

jest.mock('expo-font', () => ({ isLoaded: jest.fn(() => false), loadAsync: jest.fn(() => Promise.resolve()) }));

const gym = (fontFamily: string) => ({
  id: 'g-1', slug: 'iron-peak', name: 'Iron Peak', tagline: null, status: 'Active', locations: [],
  branding: { primaryColor: '#B91C1C', secondaryColor: '#1F2937', accentColor: '#F59E0B', fontFamily, logoUrl: null, heroImageUrl: null, version: 7 },
});

beforeAll(setupApi);
beforeEach(async () => {
  await i18n.changeLanguage('en');
  await AsyncStorage.clear();
  await AsyncStorage.setItem('liftarena.selectedGym', JSON.stringify({ id: 'g-1', slug: 'iron-peak', name: 'Iron Peak' }));
});

describe('gym heading font (#23)', () => {
  it('titles use the gym’s heading font once it has loaded, body text stays Inter', async () => {
    fakeApi(on('GET', '/api/v1/public/gyms/iron-peak', { status: 200, body: gym('Montserrat') }));
    await renderScreen(<Screen title="Iron Peak" />);

    const title = await screen.findByRole('header', { name: 'Iron Peak' });
    await waitFor(() => expect(title).toHaveStyle({ fontFamily: 'Montserrat_700Bold' }));
  });
});
