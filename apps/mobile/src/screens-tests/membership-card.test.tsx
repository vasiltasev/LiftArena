import { fireEvent, screen } from '@testing-library/react-native';
import { router } from 'expo-router';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { MembershipCard } from '@/components/MembershipCard';
import { fakeApi, on, renderScreen } from '@/test/render';

const plan = (over: Record<string, unknown> = {}) => ({
  id: 'mp-1', gymUserId: 'gu-1', planId: 'p-1', planName: 'Premium', billingType: 'Recurring', interval: 'Month', price: { amount: 250000, currency: 'MKD' },
  status: 'Active', provider: 'Manual', startedAt: '2026-12-01T10:00:00Z', currentPeriodStart: '2026-12-01T10:00:00Z', currentPeriodEnd: '2027-01-01T10:00:00Z',
  commitmentEndsAt: null, cancelAtPeriodEnd: false,
  allowances: [
    { serviceId: 's-1', serviceName: 'Gym access', serviceKind: 'Access', allowanceType: 'Unlimited', quantity: null, period: null, used: 0, remaining: null, resetsAt: null },
    { serviceId: 's-2', serviceName: 'Sauna', serviceKind: 'Facility', allowanceType: 'PerPeriod', quantity: 4, period: 'Month', used: 1, remaining: 3, resetsAt: '2027-01-01T00:00:00Z' },
  ],
  ...over,
});

beforeAll(setupApi);
beforeEach(async () => i18n.changeLanguage('en'));
afterEach(() => jest.clearAllMocks());

describe('membership card', () => {
  it('shows the running plan, until when, and what is left of limited services', async () => {
    fakeApi(on('GET', '/api/v1/gyms/g-1/me/plans', { status: 200, body: [plan(), plan({ id: 'mp-0', planName: 'Old one', status: 'Expired' })] }));
    await renderScreen(<MembershipCard gymId="g-1" />);

    expect(await screen.findByText('Premium')).toBeOnTheScreen();
    expect(screen.getByText('Active')).toBeOnTheScreen();
    expect(screen.getByText('Sauna: 3 of 4 left')).toBeOnTheScreen();
    expect(screen.queryByText('Old one')).not.toBeOnTheScreen(); // expired plans aren't "your membership"
    expect(screen.queryByText(/Gym access:/)).not.toBeOnTheScreen(); // unlimited: nothing to count

    await fireEvent.press(screen.getByText('Premium'));
    expect(router.push).toHaveBeenCalledWith({ pathname: '/membership/[id]', params: { id: 'mp-1' } });
  });

  it('says where to get a membership when there is none, and leads to the offers', async () => {
    fakeApi(on('GET', '/api/v1/gyms/g-1/me/plans', { status: 200, body: [] }));
    await renderScreen(<MembershipCard gymId="g-1" />);

    expect(await screen.findByText(/Buy one here or at the reception/)).toBeOnTheScreen();
    await fireEvent.press(screen.getByRole('button', { name: 'See offers' }));
    expect(router.push).toHaveBeenCalledWith('/offers');
  });
});
