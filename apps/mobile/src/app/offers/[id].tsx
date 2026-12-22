import { initPaymentSheet, initStripe, presentPaymentSheet } from '@stripe/stripe-react-native';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { router, useLocalSearchParams } from 'expo-router';
import { Check, CircleCheck, Hourglass } from 'lucide-react-native';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, TextInput, View } from 'react-native';
import { getGetMyPaymentsQueryKey, purchasePlan, quotePlan, useGetMyPlans, useGetPublicOffers, useGetTrainers, type PlanQuoteResponse } from '@liftarena/shared/api';
import { formatMoney, type Language } from '@liftarena/shared/format';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { useAllowanceText, useBillingText } from '@/components/OfferCard';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useTheme } from '@/theme/ThemeProvider';

/** One key per open screen: a retried "Buy" (lost answer) returns the same checkout instead of a second purchase. */
const newKey = () => `${Date.now().toString(36)}-${Math.random().toString(36).slice(2)}-${Math.random().toString(36).slice(2)}`;

type Stage = { kind: 'offer' } | { kind: 'activating'; memberPlanId: string };

/**
 * Buying an offer by card (#35, flow 3): the API creates the purchase on the gym's Stripe account, Stripe's Payment Sheet
 * takes the card, and then the app waits for Stripe's webhook to activate the plan. The app never decides that a payment
 * worked: it only shows what the server says.
 */
export default function OfferDetail() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { palette } = useTheme();
  const queryClient = useQueryClient();
  const { id } = useLocalSearchParams<{ id: string }>();
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? '';
  const offers = useGetPublicOffers(gym?.slug ?? '', { query: { enabled: Boolean(gym) } });
  const offer = offers.data?.find((o) => o.id === id);
  const billing = useBillingText();
  const allowance = useAllowanceText();
  const [key] = useState(newKey);
  const [stage, setStage] = useState<Stage>({ kind: 'offer' });
  const [sheetError, setSheetError] = useState<string | null>(null);
  const [promoOpen, setPromoOpen] = useState(false);
  const [promoText, setPromoText] = useState('');
  const [quote, setQuote] = useState<{ code: string; value: PlanQuoteResponse } | null>(null);
  const [trainerId, setTrainerId] = useState<string | null>(null);

  // Semi-personal training (#37): the member chooses their trainer before paying; full trainers can't be chosen.
  const needsTrainer = Boolean(offer?.entitlements.some((e) => e.serviceKind === 'SemiPersonal'));
  const trainers = useGetTrainers(gymId, undefined, { query: { enabled: needsTrainer } });

  // The server checks the code and prices it; the app only shows the answer.
  const applyPromo = useMutation({
    mutationFn: () => quotePlan(gymId, id, { promoCode: promoText.trim() }),
    meta: { handlesErrors: true },
    onSuccess: (value) => setQuote({ code: promoText.trim(), value }),
  });

  // While activating, ask every 2 s whether the plan is there (the webhook usually takes a second or two).
  const plans = useGetMyPlans(gymId, { query: { enabled: stage.kind === 'activating', refetchInterval: 2000 } });
  const active = stage.kind === 'activating' && plans.data?.some((p) => p.id === stage.memberPlanId && p.status === 'Active');
  // Stripe's webhook normally arrives within seconds; if it doesn't, say so instead of waiting silently.
  const [slow, setSlow] = useState(false);
  useEffect(() => {
    if (stage.kind !== 'activating') return;
    const timer = setTimeout(() => setSlow(true), 45_000);
    return () => clearTimeout(timer);
  }, [stage.kind]);

  const buy = useMutation({
    mutationFn: async () => {
      setSheetError(null);
      const body = quote || trainerId ? { promoCode: quote?.code ?? null, ...(trainerId ? { trainerGymUserId: trainerId } : {}) } : null;
      const checkout = await purchasePlan(gymId, id, body, { headers: { 'Idempotency-Key': key } });
      // Direct charge: Stripe is initialised with the gym's own connected account.
      await initStripe({ publishableKey: checkout.publishableKey, stripeAccountId: checkout.stripeAccountRef, urlScheme: 'liftarena' });
      const init = await initPaymentSheet({
        paymentIntentClientSecret: checkout.clientSecret,
        merchantDisplayName: gym?.name ?? 'LiftArena',
        returnURL: 'liftarena://stripe-redirect',
      });
      if (init.error) throw new Error(init.error.message);
      const presented = await presentPaymentSheet();
      if (presented.error) {
        if (presented.error.code !== 'Canceled') setSheetError(presented.error.message);
        return null;
      }
      return checkout.memberPlanId;
    },
    meta: { handlesErrors: true },
    onSuccess: (memberPlanId) => {
      if (!memberPlanId) return;
      setStage({ kind: 'activating', memberPlanId });
      void queryClient.invalidateQueries({ queryKey: getGetMyPaymentsQueryKey(gymId) });
    },
  });

  if (stage.kind === 'activating') {
    return (
      <Screen title={offer?.name}>
        <View className="items-center gap-4 rounded-xl border border-border bg-surface p-6">
          {active ? <CircleCheck size={48} color={palette['--color-status-success-text']} /> : <Hourglass size={48} color={palette['--color-text-secondary']} />}
          <Text accessibilityRole="header" className="text-center font-inter-semibold text-xl text-foreground">
            {active ? t('mobile.offers.activeTitle') : t('mobile.offers.activatingTitle')}
          </Text>
          <Text accessibilityLiveRegion="polite" className="text-center font-inter text-base text-muted-foreground">
            {active ? t('mobile.offers.activeBody') : t('mobile.offers.activatingBody')}
          </Text>
          {!active && slow && <Text className="text-center font-inter text-sm text-warning-text">{t('portal.activationSlow')}</Text>}
        </View>
        <Button onPress={() => router.replace('/home')}>{t('mobile.offers.backHome')}</Button>
      </Screen>
    );
  }

  return (
    <Screen back title={offer?.name ?? t('mobile.offers.title')} subtitle={gym?.name}>
      {offers.isError && <ErrorMessage error={offers.error} onRetry={() => void offers.refetch()} />}
      {offer && (
        <>
          <View className="gap-2 rounded-xl border border-border bg-surface p-4">
            <Text className="font-inter-bold text-3xl text-foreground">{formatMoney(offer.price, language)}</Text>
            <Text className="font-inter text-base text-muted-foreground">{billing(offer)}</Text>
            {offer.description && <Text className="font-inter text-base text-foreground">{offer.description}</Text>}
          </View>
          <View className="gap-2">
            <Text accessibilityRole="header" className="font-inter-semibold text-lg text-foreground">
              {t('mobile.offers.includes')}
            </Text>
            {offer.entitlements.map((e) => (
              <Text key={e.serviceId} className="font-inter text-base text-foreground">
                {`${e.serviceName} · ${allowance(e)}`}
              </Text>
            ))}
          </View>
          {offer.joiningFee.amount > 0 && (
            <Text className="font-inter text-sm text-muted-foreground">{t('mobile.offers.joiningFee', { amount: formatMoney(offer.joiningFee, language) })}</Text>
          )}
          {offer.minimumCommitmentMonths > 0 && (
            <Text className="font-inter text-sm text-muted-foreground">{t('mobile.offers.commitment', { count: offer.minimumCommitmentMonths })}</Text>
          )}
          {offer.billingType === 'Recurring' && <Text className="font-inter text-sm text-muted-foreground">{t('mobile.offers.renews')}</Text>}
          {!quote && !promoOpen && (
            <Pressable accessibilityRole="button" onPress={() => setPromoOpen(true)} className="min-h-10 justify-center">
              <Text className="font-inter-medium text-base text-foreground underline">{t('mobile.offers.havePromo')}</Text>
            </Pressable>
          )}
          {!quote && promoOpen && (
            <View className="gap-2">
              <View className="flex-row gap-2">
                <TextInput
                  accessibilityLabel={t('mobile.offers.promoCode')}
                  placeholder={t('mobile.offers.promoCode')}
                  placeholderTextColor={palette['--color-text-secondary']}
                  autoCapitalize="characters"
                  autoCorrect={false}
                  value={promoText}
                  onChangeText={setPromoText}
                  className="min-h-12 flex-1 rounded-md border border-strong bg-surface px-3 font-inter text-base text-foreground"
                />
                <View className="w-28">
                  <Button variant="outline" onPress={() => applyPromo.mutate()} disabled={!promoText.trim()} loading={applyPromo.isPending}>
                    {t('mobile.offers.apply')}
                  </Button>
                </View>
              </View>
              {applyPromo.isError && <ErrorMessage error={applyPromo.error} />}
            </View>
          )}
          {quote && (
            <View className="gap-1 rounded-lg bg-success-subtle p-3">
              <Text className="font-inter-semibold text-base text-success-text">
                {t('mobile.offers.promoApplied', { code: quote.code.toUpperCase(), price: formatMoney(quote.value.discountedPrice ?? quote.value.price, language) })}
              </Text>
              {quote.value.promoDuration === 'Repeating' && (
                <Text className="font-inter text-sm text-success-text">{t('mobile.offers.promoMonths', { count: quote.value.promoDurationMonths ?? 0 })}</Text>
              )}
              {quote.value.promoDuration === 'Once' && offer.billingType === 'Recurring' && (
                <Text className="font-inter text-sm text-success-text">{t('mobile.offers.promoOnce')}</Text>
              )}
              <Pressable accessibilityRole="button" onPress={() => setQuote(null)} className="min-h-10 justify-center">
                <Text className="font-inter text-sm text-success-text underline">{t('mobile.offers.removePromo')}</Text>
              </Pressable>
            </View>
          )}
          {needsTrainer && (
            <View className="gap-2">
              <Text accessibilityRole="header" className="font-inter-semibold text-lg text-foreground">
                {t('mobile.offers.chooseTrainer')}
              </Text>
              <Text className="font-inter text-sm text-muted-foreground">{t('mobile.offers.trainerHint')}</Text>
              {trainers.isError && <ErrorMessage error={trainers.error} onRetry={() => void trainers.refetch()} />}
              {trainers.data?.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('mobile.offers.noTrainers')}</Text>}
              <View accessibilityRole="radiogroup" accessibilityLabel={t('mobile.offers.chooseTrainer')} className="gap-2">
                {trainers.data?.map((trainer) => {
                  const selected = trainer.gymUserId === trainerId;
                  const name = `${trainer.firstName} ${trainer.lastName}`;
                  return (
                    <Pressable
                      key={trainer.gymUserId}
                      accessibilityRole="radio"
                      accessibilityLabel={trainer.available ? name : `${name}, ${t('mobile.offers.trainerFull')}`}
                      accessibilityState={{ selected, disabled: !trainer.available }}
                      disabled={!trainer.available}
                      onPress={() => setTrainerId(trainer.gymUserId)}
                      className={`min-h-12 flex-row items-center justify-between rounded-md border px-3 ${selected ? 'border-foreground bg-muted' : 'border-strong'} ${trainer.available ? '' : 'opacity-50'}`}
                    >
                      <Text className={`text-base text-foreground ${selected ? 'font-inter-semibold' : 'font-inter'}`}>{name}</Text>
                      {selected && <Check size={20} color={palette['--color-text-primary']} />}
                      {!trainer.available && <Text className="font-inter text-sm text-muted-foreground">{t('mobile.offers.trainerFull')}</Text>}
                    </Pressable>
                  );
                })}
              </View>
            </View>
          )}
          {buy.isError && <ErrorMessage error={buy.error} />}
          {sheetError && (
            <Text accessibilityRole="alert" className="font-inter text-base text-danger-text">
              {sheetError}
            </Text>
          )}
          <Button onPress={() => buy.mutate()} loading={buy.isPending} disabled={needsTrainer && !trainerId}>
            {t('mobile.offers.buy', {
              amount: formatMoney(
                quote ? quote.value.firstPayment : offer.joiningFee.amount > 0 ? { amount: offer.price.amount + offer.joiningFee.amount, currency: offer.price.currency } : offer.price,
                language,
              ),
            })}
          </Button>
        </>
      )}
    </Screen>
  );
}
