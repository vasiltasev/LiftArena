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
  it('checks the address with the shared Zod schema, in Macedonian', async () => {
    await i18n.changeLanguage('mk');
    fakeApi(on('GET', '/api/v1/me/gyms', { status: 200, body: [] }));
    await renderScreen(<ChooseGym />);

    await fireEvent.changeText(await screen.findByPlaceholderText('iron-peak'), 'Iron Peak!');
    await fireEvent.press(screen.getByText('Отвори теретана'));

    expect(await screen.findByText('Користете 3–50 мали латинични букви, бројки и цртички, на пр. iron-peak.')).toBeOnTheScreen();
  });

  it('shows the translated API error for an unknown gym', async () => {
    await i18n.changeLanguage('en');
    fakeApi(
      on('GET', '/api/v1/me/gyms', { status: 200, body: [] }),
      on('GET', /\/public\/gyms\//, { status: 404, body: { status: 404, code: 'tenancy.gym_not_found', traceId: 't-1' } }),
    );
    await renderScreen(<ChooseGym />);

    await fireEvent.changeText(await screen.findByPlaceholderText('iron-peak'), 'no-such-gym');
    await fireEvent.press(screen.getByText('Open gym'));

    expect(await screen.findByText("This gym doesn't exist or isn't available.")).toBeOnTheScreen();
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
