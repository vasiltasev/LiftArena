import AsyncStorage from '@react-native-async-storage/async-storage';
import { fireEvent, screen, waitFor } from '@testing-library/react-native';
import { router, useLocalSearchParams } from 'expo-router';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { slugFromGymLink } from '@/gym/gymLink';
import { fakeApi, on, renderScreen } from '@/test/render';
import FindGym from '@/app/find-gym';
import GymPreview from '@/app/g/[slug]';

const publicGym = {
  id: 'g-1', slug: 'iron-peak', name: 'Iron Peak', tagline: 'Lift heavy.', status: 'Active',
  branding: { primaryColor: '#B91C1C', secondaryColor: '#1F2937', accentColor: '#F59E0B', fontFamily: 'Inter', logoUrl: null, heroImageUrl: null, version: 3 },
  locations: [{ id: 'l-1', name: 'Centar', address: 'Partizanska 1', city: 'Skopje', timeZone: 'Europe/Skopje', hours: [{ dayOfWeek: 'Monday', intervals: [{ opensTimeLocal: '06:00', closesTimeLocal: '23:00' }] }] }],
};
const monthly = {
  id: 'p-1', name: 'Monthly', description: null, price: { amount: 180000, currency: 'MKD' }, billingType: 'Recurring', interval: 'Month', validityDays: null,
  locationAccess: 'AllLocations', locationIds: [], minimumCommitmentMonths: 0, joiningFee: { amount: 0, currency: 'MKD' },
  entitlements: [{ serviceId: 's-1', serviceName: 'Gym access', serviceKind: 'Access', allowanceType: 'Unlimited', quantity: null, period: null }],
};

beforeAll(setupApi);
beforeEach(async () => {
  await i18n.changeLanguage('en');
  await AsyncStorage.clear();
});
afterEach(() => jest.clearAllMocks());

describe('poster links', () => {
  it.each([
    ['https://liftarena.pages.dev/g/iron-peak', 'iron-peak'],
    ['http://localhost:5173/g/Zen-Flow/', 'zen-flow'],
    ['liftarena://g/iron-peak?from=poster', 'iron-peak'],
    ['https://example.com/other/iron-peak', null],
    ['https://example.com/g/Not A Slug', null],
    ['WIFI:S:gym;T:WPA;P:secret;;', null],
  ])('%s → %s', (text, slug) => expect(slugFromGymLink(text)).toBe(slug));
});

describe('finding a gym', () => {
  it('searches by what I type and opens the gym I tap', async () => {
    const requests = fakeApi(
      on('GET', '/api/v1/public/gyms', (request) => {
        const search = new URL(request.url).searchParams.get('search');
        return { status: 200, body: { items: search === 'iron' ? [{ id: 'g-1', slug: 'iron-peak', name: 'Iron Peak', tagline: null, logoUrl: null, cities: ['Skopje'] }] : [], page: 1, pageSize: 20, totalCount: search === 'iron' ? 1 : 0 } };
      }),
    );
    await renderScreen(<FindGym />);

    await fireEvent.changeText(screen.getByLabelText('Gym name or city'), 'iron');
    await fireEvent.press(await screen.findByText('Iron Peak', {}, { timeout: 3000 }));

    expect(screen.getByText('Skopje')).toBeOnTheScreen();
    expect(router.push).toHaveBeenCalledWith('/g/iron-peak');
    expect(requests.some((r) => r.url.includes('search=iron'))).toBe(true);
  });
});

describe('gym preview', () => {
  it('joins without buying anything, remembers the gym and opens its home', async () => {
    jest.mocked(useLocalSearchParams).mockReturnValue({ slug: 'iron-peak' });
    let joined = false;
    fakeApi(
      on('GET', '/api/v1/public/gyms/iron-peak', { status: 200, body: publicGym }),
      on('GET', '/api/v1/public/gyms/iron-peak/offers', { status: 200, body: [monthly] }),
      on('GET', '/api/v1/me/gyms', () => ({ status: 200, body: joined ? [{ gymId: 'g-1', slug: 'iron-peak', name: 'Iron Peak', gymStatus: 'Active', myStatus: 'Active', roles: ['Member'], homeLocationId: null }] : [] })),
      on('POST', '/api/v1/gyms/g-1/join', () => {
        joined = true;
        return { status: 200, body: { gymId: 'g-1', slug: 'iron-peak', name: 'Iron Peak', roles: ['Member'] } };
      }),
    );
    await renderScreen(<GymPreview />);

    expect(await screen.findByText('Monthly')).toBeOnTheScreen();
    expect(screen.getByText('Partizanska 1, Skopje')).toBeOnTheScreen();
    await fireEvent.press(screen.getByText('Join this gym'));

    await waitFor(() => expect(router.replace).toHaveBeenCalledWith('/home'));
    expect(joined).toBe(true);
    expect(JSON.parse((await AsyncStorage.getItem('liftarena.selectedGym'))!)).toMatchObject({ id: 'g-1', slug: 'iron-peak' });
  });

  it('asks for an emergency contact when the gym needs one', async () => {
    jest.mocked(useLocalSearchParams).mockReturnValue({ slug: 'iron-peak' });
    fakeApi(
      on('GET', '/api/v1/public/gyms/iron-peak', { status: 200, body: publicGym }),
      on('GET', '/api/v1/public/gyms/iron-peak/offers', { status: 200, body: [] }),
      on('GET', '/api/v1/me/gyms', { status: 200, body: [] }),
      on('POST', '/api/v1/gyms/g-1/join', { status: 409, body: { status: 409, code: 'tenancy.emergency_contact_required' } }),
    );
    await renderScreen(<GymPreview />);

    await fireEvent.press(await screen.findByText('Join this gym'));
    await fireEvent.press(await screen.findByText('Add emergency contact'));

    expect(router.push).toHaveBeenCalledWith('/account/details');
    expect(router.replace).not.toHaveBeenCalled();
  });

  it('offers Open instead of Join for a gym I’m already in', async () => {
    jest.mocked(useLocalSearchParams).mockReturnValue({ slug: 'iron-peak' });
    fakeApi(
      on('GET', '/api/v1/public/gyms/iron-peak', { status: 200, body: publicGym }),
      on('GET', '/api/v1/public/gyms/iron-peak/offers', { status: 200, body: [] }),
      on('GET', '/api/v1/me/gyms', { status: 200, body: [{ gymId: 'g-1', slug: 'iron-peak', name: 'Iron Peak', gymStatus: 'Active', myStatus: 'Active', roles: ['Member'], homeLocationId: null }] }),
    );
    await renderScreen(<GymPreview />);

    expect(await screen.findByText('Open')).toBeOnTheScreen();
    expect(screen.queryByText('Join this gym')).not.toBeOnTheScreen();
  });
});
