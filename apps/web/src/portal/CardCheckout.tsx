// The pure entry loads Stripe.js only when a payment starts, not on every page that imports this file.
import { loadStripe } from '@stripe/stripe-js/pure';
import type { Stripe, StripeElements } from '@stripe/stripe-js';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { CircleCheck, Hourglass } from 'lucide-react';
import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { purchasePlan, useGetMyPlans, useGetTrainers, type CardPurchaseResponse, type PublicOfferResponse } from '@liftarena/shared/api';
import { formatMoney, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Select } from '@/components/form';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';

type Stage = { kind: 'details' } | { kind: 'card'; checkout: CardPurchaseResponse } | { kind: 'activating'; memberPlanId: string };

/**
 * Buying an offer by card on the web (#208): the same purchase as the app's Payment Sheet (#35). The API creates the
 * plan (Incomplete) and a Stripe payment on the gym's own connected account (direct charge); Stripe's Payment Element
 * collects the card in its own iframe, so card numbers never touch LiftArena; only Stripe's webhook activates the plan,
 * so the page waits for it instead of trusting the browser. One Idempotency-Key per opened checkout.
 */
export function CardCheckout({ gymId, offer, onClose }: { gymId: string; offer: PublicOfferResponse; onClose: () => void }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const client = useQueryClient();
  const [key] = useState(() => crypto.randomUUID());
  const [stage, setStage] = useState<Stage>({ kind: 'details' });
  const [promo, setPromo] = useState('');
  const needsTrainer = offer.entitlements.some((e) => e.serviceKind === 'SemiPersonal');
  const trainers = useGetTrainers(gymId, undefined, { query: { enabled: needsTrainer } });
  const [trainerId, setTrainerId] = useState('');
  const start = useMutation({
    mutationFn: () =>
      purchasePlan(
        gymId,
        offer.id,
        promo.trim() || trainerId ? { promoCode: promo.trim() || null, ...(trainerId ? { trainerGymUserId: trainerId } : {}) } : null,
        { headers: { 'Idempotency-Key': key } },
      ),
    onSuccess: (checkout) => setStage({ kind: 'card', checkout }),
  });
  const plans = useGetMyPlans(gymId, { query: { enabled: stage.kind === 'activating', refetchInterval: 2000 } });
  const active = stage.kind === 'activating' && plans.data?.some((p) => p.id === stage.memberPlanId && p.status === 'Active');
  // Stripe's webhook normally arrives within seconds; if it doesn't, say so instead of spinning forever.
  const [slow, setSlow] = useState(false);
  useEffect(() => {
    if (stage.kind !== 'activating') return;
    const timer = setTimeout(() => setSlow(true), 45_000);
    return () => clearTimeout(timer);
  }, [stage.kind]);

  if (stage.kind === 'activating') {
    return (
      <div className="flex flex-col items-center gap-2 rounded-lg border p-6 text-center" role="status">
        {active ? <CircleCheck aria-hidden className="size-10 text-success-text" /> : <Hourglass aria-hidden className="size-10 text-muted-foreground" />}
        <p className="font-semibold">{t(active ? 'mobile.offers.activeTitle' : 'mobile.offers.activatingTitle')}</p>
        <p className="text-sm text-muted-foreground">{t(active ? 'mobile.offers.activeBody' : 'mobile.offers.activatingBody')}</p>
        {!active && slow && <p className="text-sm text-warning-text">{t('portal.activationSlow')}</p>}
        <Button variant="secondary" onClick={() => (void client.invalidateQueries({ predicate: (q) => /\/me\/(plans|payments)/.test(String(q.queryKey[0])) }), onClose())}>
          {t('portal.done')}
        </Button>
      </div>
    );
  }

  if (stage.kind === 'card') {
    return <CardForm checkout={stage.checkout} onPaid={() => setStage({ kind: 'activating', memberPlanId: stage.checkout.memberPlanId })} onCancel={onClose} />;
  }

  return (
    <div className="space-y-3 rounded-lg border p-4">
      {needsTrainer && (
        <Field id={`trainer-${offer.id}`} label={t('portal.chooseTrainer')}>
          <Select id={`trainer-${offer.id}`} value={trainerId} onChange={(e) => setTrainerId(e.target.value)}>
            <option value="">{t('demo.choose')}</option>
            {(trainers.data ?? []).map((tr) => (
              <option key={tr.gymUserId} value={tr.gymUserId} disabled={!tr.available}>
                {tr.firstName} {tr.lastName}
                {tr.available ? '' : ` (${t('portal.trainerFull')})`}
              </option>
            ))}
          </Select>
        </Field>
      )}
      <Field id={`promo-${offer.id}`} label={t('portal.promoCode')} optional>
        <Input id={`promo-${offer.id}`} value={promo} onChange={(e) => setPromo(e.target.value.toUpperCase())} maxLength={40} />
      </Field>
      {start.isError && <ErrorMessage error={start.error} />}
      <div className="flex gap-2">
        <Button disabled={start.isPending || (needsTrainer && !trainerId)} onClick={() => start.mutate()}>
          {t('portal.continueToCard', { price: formatMoney(offer.price, language) })}
        </Button>
        <Button variant="ghost" onClick={onClose}>
          {t('portal.cancel')}
        </Button>
      </div>
    </div>
  );
}

/** Stripe's Payment Element, mounted for the gym's connected account, in the page's light or dark look. */
function CardForm({ checkout, onPaid, onCancel }: { checkout: CardPurchaseResponse; onPaid: () => void; onCancel: () => void }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const host = useRef<HTMLDivElement>(null);
  const stripe = useRef<Stripe | null>(null);
  const elements = useRef<StripeElements | null>(null);
  const [ready, setReady] = useState(false);
  const [paying, setPaying] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    void loadStripe(checkout.publishableKey, { stripeAccount: checkout.stripeAccountRef, locale: language === 'mk' ? 'auto' : 'en' }).then((loaded) => {
      if (cancelled || !loaded || !host.current) return;
      const dark = document.documentElement.dataset.theme === 'dark';
      const created = loaded.elements({ clientSecret: checkout.clientSecret, appearance: { theme: dark ? 'night' : 'stripe' } });
      created.create('payment').mount(host.current);
      stripe.current = loaded;
      elements.current = created;
      setReady(true);
    });
    return () => {
      cancelled = true;
    };
  }, [checkout, language]);

  const pay = async () => {
    if (!stripe.current || !elements.current) return;
    setPaying(true);
    setError(null);
    // No redirect unless the card needs one (3-D Secure in a new page); the plan is activated by the webhook.
    const result = await stripe.current.confirmPayment({ elements: elements.current, redirect: 'if_required', confirmParams: { return_url: window.location.href } });
    setPaying(false);
    if (result.error) {
      setError(result.error.message ?? t('portal.cardFailed'));
      return;
    }
    onPaid();
  };

  return (
    <div className="space-y-3 rounded-lg border p-4">
      <div ref={host} aria-label={t('portal.cardDetails')} />
      {!ready && <p className="text-sm text-muted-foreground">{t('portal.loadingCard')}</p>}
      {error && <p className="text-sm text-danger-text" role="alert">{error}</p>}
      <div className="flex gap-2">
        <Button disabled={!ready || paying} onClick={() => void pay()}>
          {t('portal.pay', { total: formatMoney(checkout.total, language) })}
        </Button>
        <Button variant="ghost" onClick={onCancel}>
          {t('portal.cancel')}
        </Button>
      </div>
      <p className="text-xs text-muted-foreground">{t('portal.cardSafe')}</p>
    </div>
  );
}
