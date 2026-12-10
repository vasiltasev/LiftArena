import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Banknote, CircleAlert, CircleCheck, CreditCard } from 'lucide-react';
import { useEffect, useRef } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import {
  chooseManualPaymentsOnly,
  connectPaymentAccount,
  getGetOnboardingQueryKey,
  getGetPaymentAccountQueryKey,
  useGetPaymentAccount,
} from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Skeleton } from '@/components/Skeleton';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { useGymAccess } from '@/gym/useGymAccess';

/**
 * How the gym gets paid (#34): connect its own Stripe account for card payments (Stripe's hosted onboarding, then back
 * here), or keep to cash and bank transfer. Members' card payments go straight to the gym's Stripe account; LiftArena
 * takes no fee. Used in Settings → Payments and in the setup wizard.
 */
export function PaymentsSettings({ onManualOnly }: { onManualOnly?: () => void }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const [search, setSearch] = useSearchParams();
  // Back from Stripe (?stripe=return): ask Stripe now instead of waiting for the webhook. "refresh" means the link
  // expired: open a new one.
  const back = search.get('stripe');
  const account = useGetPaymentAccount(gymId, { refresh: back === 'return' }, { query: { enabled: Boolean(gymId) && access.can('Billing.Manage') } });

  const connect = useMutation({
    mutationFn: () => connectPaymentAccount(gymId),
    meta: { handlesErrors: true },
    onSuccess: ({ url }) => window.location.assign(url), // Stripe's hosted onboarding
  });
  const manualOnly = useMutation({
    mutationFn: () => chooseManualPaymentsOnly(gymId),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: getGetOnboardingQueryKey(gymId) });
      onManualOnly?.();
    },
  });

  const reopened = useRef(false);
  useEffect(() => {
    if (back === 'refresh' && gymId && !reopened.current) {
      reopened.current = true;
      setSearch({}, { replace: true });
      connect.mutate();
    }
  }, [back, gymId, connect, setSearch]);
  useEffect(() => {
    if (back === 'return' && account.data) {
      void queryClient.invalidateQueries({ queryKey: getGetOnboardingQueryKey(gymId) });
      void queryClient.invalidateQueries({ queryKey: getGetPaymentAccountQueryKey(gymId) });
    }
  }, [back, account.data, gymId, queryClient]);

  if (access.gym && !access.isPending && !access.can('Billing.Manage')) {
    return <p className="text-muted-foreground">{t('settings.notAllowed')}</p>;
  }
  if (account.isError) {
    return <ErrorMessage error={account.error} onRetry={() => void account.refetch()} />;
  }
  if (!account.data) {
    return <Skeleton className="h-48 w-full" />;
  }

  const status = account.data.status;
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle className="flex items-center gap-2">
            <CreditCard aria-hidden className="size-5" />
            <h2 className="text-lg font-semibold">{t('payments.cardTitle')}</h2>
          </CardTitle>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          <p className="text-muted-foreground">{t('payments.cardHint')}</p>
          {!account.data.stripeConfigured && <p className="text-warning-text">{t('payments.notConfigured')}</p>}
          {status === 'Ready' && (
            <p className="flex items-center gap-2 text-success-text">
              <CircleCheck aria-hidden className="size-4" />
              {account.data.payoutsEnabled ? t('payments.ready') : t('payments.readyNoPayouts')}
            </p>
          )}
          {status === 'DetailsNeeded' && (
            <p className="flex items-center gap-2 text-warning-text">
              <CircleAlert aria-hidden className="size-4" />
              {t('payments.detailsNeeded')}
            </p>
          )}
          {connect.isError && <ErrorMessage error={connect.error} />}
          {account.data.stripeConfigured && status !== 'Ready' && (
            <Button disabled={connect.isPending} onClick={() => connect.mutate()}>
              {status === 'NotConnected' ? t('payments.connect') : t('payments.continue')}
            </Button>
          )}
          {status === 'Ready' && (
            <a href="https://dashboard.stripe.com" target="_blank" rel="noreferrer" className="inline-block underline underline-offset-4">
              {t('payments.openStripe')}
            </a>
          )}
        </CardContent>
      </Card>
      {status !== 'Ready' && (
        <Card>
          <CardHeader>
            <CardTitle className="flex items-center gap-2">
              <Banknote aria-hidden className="size-5" />
              <h2 className="text-lg font-semibold">{t('payments.manualTitle')}</h2>
            </CardTitle>
          </CardHeader>
          <CardContent className="space-y-3 text-sm">
            <p className="text-muted-foreground">{t('payments.manualHint')}</p>
            <Button variant="outline" disabled={manualOnly.isPending} onClick={() => manualOnly.mutate()}>
              {t('payments.manualOnly')}
            </Button>
          </CardContent>
        </Card>
      )}
    </div>
  );
}
