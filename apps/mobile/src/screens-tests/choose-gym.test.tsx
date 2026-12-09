import { fireEvent, screen } from '@testing-library/react-native';
import { router } from 'expo-router';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { fakeApi, on, renderScreen } from '@/test/render';
import ChooseGym from '@/app/choose-gym';

const ironPeak = { gymId: 'g-1', slug: 'iron-peak', name: 'Iron Peak', gymStatus: 'Active', myStatus: 'Active', roles: ['Member'], homeLocationId: null };
const zenFlow = { ...ironPeak, gymId: 'g-2', slug: 'zen-flow', name: 'Zen Flow', roles: ['Trainer', 'Member'] };

beforeAll(setupApi);
afterEach(() => jest.clearAllMocks());

describe('choose gym screen', () => {
  it('offers finding a gym, scanning its poster, and the demo gyms', async () => {
    await i18n.changeLanguage('mk');
    fakeApi(on('GET', '/api/v1/me/gyms', { status: 200, body: [] }));
    await renderScreen(<ChooseGym />);

    await fireEvent.press(await screen.findByText('Најди теретана'));
    expect(router.push).toHaveBeenCalledWith('/find-gym');
    await fireEvent.press(screen.getByText('Скенирај постер'));
    expect(router.push).toHaveBeenCalledWith('/scan-gym');
    await fireEvent.press(screen.getByText('zen-flow'));
    expect(router.push).toHaveBeenCalledWith('/g/zen-flow');
  });

  it('lists my gyms with my roles and opens the one I pick', async () => {
    await i18n.changeLanguage('en');
    fakeApi(on('GET', '/api/v1/me/gyms', { status: 200, body: [ironPeak, zenFlow] }));
    await renderScreen(<ChooseGym />);

    expect(await screen.findByText('Trainer · Member')).toBeOnTheScreen();
    await fireEvent.press(screen.getByText('Zen Flow'));

    expect(router.replace).toHaveBeenCalledWith('/home');
  });

  it('shows a suspended membership but does not open it', async () => {
    await i18n.changeLanguage('en');
    fakeApi(on('GET', '/api/v1/me/gyms', { status: 200, body: [ironPeak, { ...zenFlow, myStatus: 'Suspended' }] }));
    await renderScreen(<ChooseGym />);

    expect(await screen.findByText(/^Your access is suspended/)).toBeOnTheScreen();
    await fireEvent.press(screen.getByText('Zen Flow'));

    expect(router.replace).not.toHaveBeenCalled();
  });
});
