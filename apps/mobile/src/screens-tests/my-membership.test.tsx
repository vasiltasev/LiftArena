import { fireEvent, screen } from '@testing-library/react-native';
import AsyncStorage from '@react-native-async-storage/async-storage';
import { initPaymentSheet, initStripe } from '@stripe/stripe-react-native';
import { useLocalSearchParams } from 'expo-router';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { fakeApi, on, renderScreen } from '@/test/render';
import MyMembership from '@/app/membership/[id]';

const plan = (over: Record<string, unknown> = {}) => ({
  id: 'mp-1', gymUserId: 'gu-1', planId: 'p-1', planName: 'Monthly', billingType: 'Recurring', interval: 'Month', price: { amount: 180000, currency: 'MKD' },
  status: 'Active', provider: 'Stripe', startedAt: '2026-11-10T10:00:00Z', currentPeriodStart: '2026-12-10T10:00:00Z', currentPeriodEnd: '2027-01-10T10:00:00Z',
  commitmentEndsAt: null, cancelAtPeriodEnd: false, allowances: [], cancellationReason: null, commitmentOverridden: false, maxFreezeDaysPerYear: 30,
  freezeDaysLeft: 30, freeze: null, pastDueSince: null, paidByCard: true,
  ...over,
});

beforeAll(setupApi);
beforeEach(async () => {
  await i18n.changeLanguage('en');
  await AsyncStorage.setItem('liftarena.selectedGym', JSON.stringify({ id: 'g-1', slug: 'iron-peak', name: 'Iron Peak' }));
  jest.mocked(useLocalSearchParams).mockReturnValue({ id: 'mp-1' });
});
afterEach(() => jest.clearAllMocks());

describe('my membership', () => {
  it('cancels at the end of the paid period after a named confirmation, and can keep it again', async () => {
    const requests = fakeApi(
      on('GET', '/api/v1/gyms/g-1/me/plans', { status: 200, body: [plan()] }),
      on('POST', '/api/v1/gyms/g-1/member-plans/mp-1/cancel', { status: 200, body: plan({ cancelAtPeriodEnd: true }) }),
      on('POST', '/api/v1/gyms/g-1/member-plans/mp-1/undo-cancel', { status: 200, body: plan() }),
    );
    await renderScreen(<MyMembership />);

    expect(await screen.findByText(/Renews on/)).toBeOnTheScreen();
    await fireEvent.press(screen.getByRole('button', { name: 'Cancel membership' }));
    await fireEvent.changeText(screen.getByLabelText('Why are you leaving? (optional)'), 'Moving away');
    await fireEvent.press(screen.getByRole('button', { name: /^Cancel on/ }));

    expect(await screen.findByText(/won't renew/)).toBeOnTheScreen();
    expect(requests.find((r) => r.url.endsWith('/cancel'))?.body).toEqual({ reason: 'Moving away' });

    await fireEvent.press(screen.getByRole('button', { name: 'Keep my membership' }));
    expect(await screen.findByText(/Renews on/)).toBeOnTheScreen();
  });

  it('hides cancelling during the minimum commitment and says to ask the gym', async () => {
    fakeApi(on('GET', '/api/v1/gyms/g-1/me/plans', { status: 200, body: [plan({ commitmentEndsAt: '2027-06-10T10:00:00Z' })] }));
    await renderScreen(<MyMembership />);

    expect(await screen.findByText(/Minimum commitment until/)).toBeOnTheScreen();
    expect(screen.queryByRole('button', { name: 'Cancel membership' })).not.toBeOnTheScreen();
  });

  it('freezes for the typed dates, shows the server’s reason when refused, and removes the freeze', async () => {
    let refused = true;
    const frozen = plan({ freeze: { id: 'f-1', startsOn: '2026-12-20', endsOn: '2026-12-29', days: 10 }, freezeDaysLeft: 20, currentPeriodEnd: '2027-01-20T10:00:00Z' });
    const requests = fakeApi(
      on('GET', '/api/v1/gyms/g-1/me/plans', { status: 200, body: [plan()] }),
      on('POST', '/api/v1/gyms/g-1/member-plans/mp-1/freeze', () =>
        refused
          ? { status: 400, body: { status: 400, code: 'common.validation_failed', errors: { startsOn: ['billing.freeze_dates_invalid'] } } }
          : { status: 200, body: frozen }),
      on('DELETE', '/api/v1/gyms/g-1/member-plans/mp-1/freezes/f-1', { status: 200, body: plan() }),
    );
    await renderScreen(<MyMembership />);

    await fireEvent.press(await screen.findByRole('button', { name: 'Freeze membership' }));
    expect(screen.getByText(/30 freeze days left/)).toBeOnTheScreen();
    await fireEvent.changeText(screen.getByLabelText('First day'), '20122026');
    await fireEvent.changeText(screen.getByLabelText('Last day'), '29122026');
    await fireEvent.press(screen.getByRole('button', { name: 'Freeze' }));
    expect(await screen.findByText(/Choose dates from today/)).toBeOnTheScreen();

    refused = false;
    await fireEvent.press(screen.getByRole('button', { name: 'Freeze' }));
    expect(await screen.findByText(/Frozen from/)).toBeOnTheScreen();
    expect(requests.filter((r) => r.url.endsWith('/freeze')).at(-1)?.body).toEqual({ startsOn: '2026-12-20', endsOn: '2026-12-29', reason: null });

    await fireEvent.press(screen.getByRole('button', { name: 'Remove this freeze' }));
    expect(await screen.findByRole('button', { name: 'Freeze membership' })).toBeOnTheScreen();
  });

  it('saves a new card with the Payment Sheet in setup mode on the gym’s Stripe account', async () => {
    fakeApi(
      on('GET', '/api/v1/gyms/g-1/me/plans', { status: 200, body: [plan({ status: 'PastDue', pastDueSince: '2027-01-10T10:00:00Z' })] }),
      on('POST', '/api/v1/gyms/g-1/me/payment-method', { status: 200, body: { clientSecret: 'seti_1_secret', stripeAccountRef: 'acct_gym', publishableKey: 'pk_test_x' } }),
    );
    await renderScreen(<MyMembership />);

    expect(await screen.findByText(/last payment didn't go through/)).toBeOnTheScreen();
    expect(screen.queryByRole('button', { name: 'Freeze membership' })).not.toBeOnTheScreen(); // not while overdue
    await fireEvent.press(screen.getByRole('button', { name: 'Update card' }));

    expect(await screen.findByText(/Card saved/)).toBeOnTheScreen();
    expect(initStripe).toHaveBeenCalledWith(expect.objectContaining({ stripeAccountId: 'acct_gym' }));
    expect(initPaymentSheet).toHaveBeenCalledWith(expect.objectContaining({ setupIntentClientSecret: 'seti_1_secret' }));
  });

  it('changes the semi-personal trainer from the renewal, and can keep the current one', async () => {
    const semi = plan({ provider: 'Manual', paidByCard: false, trainerGymUserId: 'gu-marko', trainerName: 'Marko Ilievski', nextTrainerGymUserId: null, nextTrainerName: null, trainerChangesAt: null });
    const planned = { ...semi, nextTrainerGymUserId: 'gu-elena', nextTrainerName: 'Elena Stojanova', trainerChangesAt: semi.currentPeriodEnd };
    const requests = fakeApi(
      on('GET', '/api/v1/gyms/g-1/me/plans', { status: 200, body: [semi] }),
      on('GET', '/api/v1/gyms/g-1/locations', { status: 200, body: [{ id: 'loc-1', name: 'Centar', address: null, city: null, timeZone: 'Europe/Skopje', maxCapacity: null, isActive: true, hours: [] }] }),
      on('GET', '/api/v1/gyms/g-1/staff/gu-marko/availability', { status: 200, body: [] }),
      on('GET', '/api/v1/gyms/g-1/trainers', {
        status: 200,
        body: [
          { gymUserId: 'gu-marko', firstName: 'Marko', lastName: 'Ilievski', clients: 3, maxClients: 15, available: true },
          { gymUserId: 'gu-elena', firstName: 'Elena', lastName: 'Stojanova', clients: 4, maxClients: 15, available: true },
          { gymUserId: 'gu-sara', firstName: 'Sara', lastName: 'Full', clients: 15, maxClients: 15, available: false },
        ],
      }),
      on('POST', '/api/v1/gyms/g-1/member-plans/mp-1/trainer-change', { status: 200, body: planned }),
      on('DELETE', '/api/v1/gyms/g-1/member-plans/mp-1/trainer-change', { status: 200, body: semi }),
    );
    await renderScreen(<MyMembership />);

    await fireEvent.press(await screen.findByRole('button', { name: 'Change trainer at renewal' }));
    expect(await screen.findByText(/You stay with Marko Ilievski until your membership renews on 10 Jan 2027/)).toBeOnTheScreen();
    expect(await screen.findByRole('button', { name: /Sara Full/ })).toBeDisabled(); // the trainer list loads after the text
    expect(requests.find((r) => r.url.includes('/trainers'))?.url).toContain('availableOn=2027-01-10');
    await fireEvent.press(screen.getByRole('button', { name: /Elena Stojanova/ }));

    expect(await screen.findByText(/From .*2027 your trainer is Elena Stojanova\./)).toBeOnTheScreen();
    expect(requests.find((r) => r.method === 'POST' && r.url.endsWith('/trainer-change'))?.body).toEqual({ trainerGymUserId: 'gu-elena' });
    await fireEvent.press(screen.getByRole('button', { name: 'Keep Marko Ilievski' }));
    expect(await screen.findByRole('button', { name: 'Change trainer at renewal' })).toBeOnTheScreen();
  });
});
