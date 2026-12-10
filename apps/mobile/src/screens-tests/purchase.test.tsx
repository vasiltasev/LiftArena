import { fireEvent, screen, waitFor } from '@testing-library/react-native';
import AsyncStorage from '@react-native-async-storage/async-storage';
import { initPaymentSheet, initStripe, presentPaymentSheet } from '@stripe/stripe-react-native';
import { useLocalSearchParams } from 'expo-router';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { fakeApi, on, renderScreen } from '@/test/render';
import OfferDetail from '@/app/offers/[id]';

const mkd = (denars: number) => ({ amount: denars * 100, currency: 'MKD' });
const offer = {
  id: 'p-1', name: 'Monthly', description: null, price: mkd(1800), billingType: 'Recurring', interval: 'Month', validityDays: null, locationAccess: 'AllLocations',
  locationIds: [], minimumCommitmentMonths: 0, joiningFee: mkd(500),
  entitlements: [{ serviceId: 's-1', serviceName: 'Gym access', serviceKind: 'Access', allowanceType: 'Unlimited', quantity: null, period: null },
    { serviceId: 's-2', serviceName: 'Sauna', serviceKind: 'Facility', allowanceType: 'PerPeriod', quantity: 4, period: 'Month' }],
};
const checkout = { memberPlanId: 'mp-1', mode: 'Subscription', clientSecret: 'pi_123_secret_abc', stripeAccountRef: 'acct_gym', publishableKey: 'pk_test_x', total: mkd(2300) };
const activePlan = {
  id: 'mp-1', gymUserId: 'gu-1', planId: 'p-1', planName: 'Monthly', billingType: 'Recurring', interval: 'Month', price: mkd(1800), status: 'Active', provider: 'Stripe',
  startedAt: '2026-12-10T10:00:00Z', currentPeriodStart: '2026-12-10T10:00:00Z', currentPeriodEnd: '2027-01-10T10:00:00Z', commitmentEndsAt: null, cancelAtPeriodEnd: false, allowances: [],
};

beforeAll(setupApi);
beforeEach(async () => {
  await i18n.changeLanguage('en');
  await AsyncStorage.setItem('liftarena.selectedGym', JSON.stringify({ id: 'g-1', slug: 'iron-peak', name: 'Iron Peak' }));
  jest.mocked(useLocalSearchParams).mockReturnValue({ id: 'p-1' });
});
afterEach(() => jest.clearAllMocks());

describe('buying an offer by card', () => {
  it('pays with the Payment Sheet on the gym’s Stripe account, then waits for the server to activate the plan', async () => {
    let paid = false;
    fakeApi(
      on('GET', '/api/v1/public/gyms/iron-peak/offers', { status: 200, body: [offer] }),
      on('POST', '/api/v1/gyms/g-1/plans/p-1/purchase', { status: 200, body: checkout }),
      on('GET', '/api/v1/gyms/g-1/me/plans', () => ({ status: 200, body: paid ? [activePlan] : [] })),
    );
    await renderScreen(<OfferDetail />);

    expect(await screen.findByText('Sauna · 4 a month')).toBeOnTheScreen();
    expect(screen.getByText('Gym access · unlimited')).toBeOnTheScreen();
    expect(screen.getByText(/one-time joining fee of/)).toBeOnTheScreen();
    await fireEvent.press(screen.getByRole('button', { name: /^Pay/ }));

    expect(await screen.findByText('Payment received')).toBeOnTheScreen();
    expect(initStripe).toHaveBeenCalledWith(expect.objectContaining({ publishableKey: 'pk_test_x', stripeAccountId: 'acct_gym' }));
    expect(initPaymentSheet).toHaveBeenCalledWith(expect.objectContaining({ paymentIntentClientSecret: 'pi_123_secret_abc', merchantDisplayName: 'Iron Peak' }));
    const purchases = jest.mocked(globalThis.fetch).mock.calls.filter(([url]) => String(url).endsWith('/purchase'));
    expect(purchases).toHaveLength(1);
    expect(new Headers(purchases[0]![1]?.headers).get('Idempotency-Key')).toBeTruthy();

    paid = true; // Stripe's webhook arrived on the server
    expect(await screen.findByText("You're in!", {}, { timeout: 5000 })).toBeOnTheScreen();
  });

  it('closing the sheet buys nothing and says nothing', async () => {
    jest.mocked(presentPaymentSheet).mockResolvedValueOnce({ error: { code: 'Canceled', message: 'The payment flow has been canceled', localizedMessage: '', declineCode: null, stripeErrorCode: null, type: null } } as never);
    fakeApi(
      on('GET', '/api/v1/public/gyms/iron-peak/offers', { status: 200, body: [offer] }),
      on('POST', '/api/v1/gyms/g-1/plans/p-1/purchase', { status: 200, body: checkout }),
    );
    await renderScreen(<OfferDetail />);

    await fireEvent.press(await screen.findByRole('button', { name: /^Pay/ }));
    await waitFor(() => expect(presentPaymentSheet).toHaveBeenCalled());
    expect(screen.queryByText('Payment received')).toBeNull();
    expect(screen.queryByText(/canceled/)).toBeNull();
  });

  it('a promo code is priced by the server and sent with the purchase', async () => {
    let purchaseBody: unknown;
    fakeApi(
      on('GET', '/api/v1/public/gyms/iron-peak/offers', { status: 200, body: [offer] }),
      on('GET', '/api/v1/gyms/g-1/plans/p-1/quote', (request) =>
        new URL(request.url).searchParams.get('promoCode') === 'SPRING'
          ? { status: 200, body: { price: mkd(1800), discountedPrice: mkd(1440), joiningFee: mkd(500), firstPayment: mkd(1940), promoDuration: 'Repeating', promoDurationMonths: 3 } }
          : { status: 400, body: { status: 400, code: 'billing.promo_invalid' } }),
      on('POST', '/api/v1/gyms/g-1/plans/p-1/purchase', (request) => {
        purchaseBody = request.body;
        return { status: 200, body: checkout };
      }),
    );
    await renderScreen(<OfferDetail />);

    await fireEvent.press(await screen.findByRole('button', { name: 'Have a promo code?' }));
    await fireEvent.changeText(screen.getByLabelText('Promo code'), 'NOPE');
    await fireEvent.press(screen.getByRole('button', { name: 'Apply' }));
    expect(await screen.findByText("This promo code isn't valid for this offer.")).toBeOnTheScreen();

    await fireEvent.changeText(screen.getByLabelText('Promo code'), 'SPRING');
    await fireEvent.press(screen.getByRole('button', { name: 'Apply' }));
    expect(await screen.findByText(/For the first 3 months, then the normal price/)).toBeOnTheScreen();
    await fireEvent.press(screen.getByRole('button', { name: /^Pay .*1[.,]940/ }));

    await waitFor(() => expect(purchaseBody).toEqual({ promoCode: 'SPRING' }));
  });

  it('a gym without card payments says to pay at the reception', async () => {
    fakeApi(
      on('GET', '/api/v1/public/gyms/iron-peak/offers', { status: 200, body: [offer] }),
      on('POST', '/api/v1/gyms/g-1/plans/p-1/purchase', { status: 409, body: { status: 409, code: 'billing.card_payments_unavailable' } }),
    );
    await renderScreen(<OfferDetail />);

    await fireEvent.press(await screen.findByRole('button', { name: /^Pay/ }));
    expect(await screen.findByText("This gym doesn't take card payments yet. Pay at the reception.")).toBeOnTheScreen();
    expect(initPaymentSheet).not.toHaveBeenCalled();
  });

  it('a semi-personal offer needs a trainer; full trainers can’t be chosen', async () => {
    let purchaseBody: unknown;
    const withTrainer = { ...offer, joiningFee: mkd(0), entitlements: [{ serviceId: 's-3', serviceName: 'Training with a trainer', serviceKind: 'SemiPersonal', allowanceType: 'Unlimited', quantity: null, period: null }] };
    fakeApi(
      on('GET', '/api/v1/public/gyms/iron-peak/offers', { status: 200, body: [withTrainer] }),
      on('GET', '/api/v1/gyms/g-1/trainers', {
        status: 200,
        body: [
          { gymUserId: 'gu-t1', firstName: 'Marko', lastName: 'Ilievski', clients: 15, maxClients: 15, available: false },
          { gymUserId: 'gu-t2', firstName: 'Elena', lastName: 'Stojanova', clients: 3, maxClients: 15, available: true },
        ],
      }),
      on('POST', '/api/v1/gyms/g-1/plans/p-1/purchase', (request) => {
        purchaseBody = request.body;
        return { status: 200, body: checkout };
      }),
      on('GET', '/api/v1/gyms/g-1/me/plans', { status: 200, body: [] }),
    );
    await renderScreen(<OfferDetail />);

    expect(await screen.findByText('Choose your trainer')).toBeOnTheScreen();
    const pay = screen.getByRole('button', { name: /^Pay/ });
    expect(pay).toBeDisabled();
    expect(await screen.findByRole('radio', { name: 'Marko Ilievski, Full' })).toBeDisabled();
    await fireEvent.press(screen.getByRole('radio', { name: 'Elena Stojanova' }));
    await fireEvent.press(pay);

    await waitFor(() => expect(purchaseBody).toEqual({ promoCode: null, trainerGymUserId: 'gu-t2' }));
  });
});
