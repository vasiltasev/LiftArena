import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Check, CircleCheck, CreditCard, Landmark } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import {
  getGetGymSubscriptionQueryKey,
  openBillingPortal,
  startPlatformCheckout,
  useGetGymSubscription,
  useGetPlatformPlans,
  type GymSubscriptionResponse,
  type PlatformInterval,
  type PlatformPlanResponse,
} from '@liftarena/shared/api';
import { formatDate, formatMoney, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { useGymAccess } from '@/gym/useGymAccess';
import { cn } from 'cn';

const day = (instant: string) => instant.slice(0, 10);
const isPaid = (data: GymSubscriptionResponse | undefined) => data?.status === 'Active' || data?.status === 'PastDue';

/**
 * Settings → Subscription (#38): the gym's LiftArena plan. Owners see their trial or plan, what the plan's limits leave,
 * and choose a plan in Stripe Checkout (LiftArena's own Stripe account) or manage it in Stripe's billing portal. Back
 * from Checkout the page waits for Stripe's webhook: the plan only changes when Stripe says it's paid.
 */
export default function SubscriptionPage() {
  const { t } = useTranslation();
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const allowed = access.can('Billing.Manage');
  const [search] = useSearchParams();
  const back = search.get('checkout') === 'done';
  const [gaveUp, setGaveUp] = useState(false);
  // Back from Checkout: ask every 2 s until Stripe's webhook has activated the plan (at most a minute).
  const subscription = useGetGymSubscription(gymId, {
    query: {
      enabled: Boolean(gymId) && allowed,
      refetchInterval: (query) => (back && !gaveUp && !isPaid(query.state.data) ? 2000 : false),
    },
  });
  const plans = useGetPlatformPlans();
  const paid = isPaid(subscription.data);

  useEffect(() => {
    if (!back) return;
    const stop = setTimeout(() => setGaveUp(true), 60_000);
    return () => clearTimeout(stop);
  }, [back]);

  return (
    <div className="mx-auto max-w-4xl space-y-6">
      <div className="space-y-1">
        <h1 className="font-heading text-2xl font-bold">{t('subscription.title')}</h1>
        <p className="text-muted-foreground">{t('subscription.hint')}</p>
      </div>
      {access.gym && !access.isPending && !allowed && <p className="text-muted-foreground">{t('subscription.ownerOnly')}</p>}
      {subscription.isError && <ErrorMessage error={subscription.error} onRetry={() => void subscription.refetch()} />}
      {allowed && subscription.isPending && <Skeleton className="h-40 w-full" />}
      {back && (
        <div role="status" className="flex gap-3 rounded-lg bg-success-subtle p-4 text-success-text">
          <CircleCheck aria-hidden className="mt-0.5 size-5 shrink-0" />
          <p>{paid ? t('subscription.checkoutDone') : t('subscription.checkoutWaiting')}</p>
        </div>
      )}
      {subscription.data && (
        <>
          <Current gymId={gymId} data={subscription.data} plans={plans.data ?? []} />
          <Plans gymId={gymId} data={subscription.data} plans={plans.data ?? []} />
        </>
      )}
    </div>
  );
}

function Current({ gymId, data, plans }: { gymId: string; data: GymSubscriptionResponse; plans: PlatformPlanResponse[] }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const plan = plans.find((p) => p.code === data.planCode);
  const portal = useMutation({
    mutationFn: () => openBillingPortal(gymId),
    meta: { handlesErrors: true },
    onSuccess: ({ url }) => window.location.assign(url),
  });

  const status =
    data.gymStatus === 'Trial' && data.trialEndsAt
      ? t('subscription.trialUntil', { date: formatDate(day(data.trialEndsAt), language) })
      : data.provider === 'Manual' && data.paidUntil
        ? t('subscription.transferUntil', { date: formatDate(day(data.paidUntil), language) })
        : data.cancelAtPeriodEnd && data.currentPeriodEnd
          ? t('subscription.endsOn', { date: formatDate(day(data.currentPeriodEnd), language) })
          : data.currentPeriodEnd && data.provider === 'Stripe' && data.status === 'Active'
            ? t('subscription.renewsOn', { date: formatDate(day(data.currentPeriodEnd), language) })
            : null;

  return (
    <Card>
      <CardHeader className="flex flex-row flex-wrap items-center justify-between gap-3 space-y-0">
        <CardTitle>
          <h2 className="text-lg font-semibold">{plan ? t('subscription.planName', { name: plan.name }) : t('subscription.noPlan')}</h2>
        </CardTitle>
        <Badge variant={data.gymStatus === 'Active' || data.gymStatus === 'Trial' ? 'success' : 'warning'}>{t(`subscription.gymStatuses.${data.gymStatus}`)}</Badge>
      </CardHeader>
      <CardContent className="space-y-4">
        {status && <p>{status}</p>}
        {data.gymStatus === 'PastDue' && <p className="text-warning-text">{t('subscription.pastDue')}</p>}
        <dl className="grid gap-3 sm:grid-cols-2">
          <Usage label={t('subscription.locations')} used={data.usage.activeLocations} max={data.limits.maxLocations} />
          <Usage label={t('subscription.members')} used={data.usage.activeMembers} max={data.limits.maxActiveMembers} />
        </dl>
        {data.gymStatus === 'Trial' && <p className="text-sm text-muted-foreground">{t('subscription.trialLimits')}</p>}
        {data.canOpenPortal && (
          <Button variant="outline" onClick={() => portal.mutate()} disabled={portal.isPending}>
            <CreditCard aria-hidden />
            {t('subscription.manage')}
          </Button>
        )}
        {portal.isError && <ErrorMessage error={portal.error} />}
      </CardContent>
    </Card>
  );
}

function Usage({ label, used, max }: { label: string; used: number; max: number | null }) {
  const { t } = useTranslation();
  const full = max !== null && used >= max;
  return (
    <div className="space-y-1">
      <dt className="text-sm text-muted-foreground">{label}</dt>
      <dd className={cn('font-medium', full && 'text-warning-text')}>
        {max === null ? t('subscription.usedUnlimited', { used }) : t('subscription.usedOf', { used, max })}
      </dd>
    </div>
  );
}

function Plans({ gymId, data, plans }: { gymId: string; data: GymSubscriptionResponse; plans: PlatformPlanResponse[] }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const queryClient = useQueryClient();
  const [interval, setBilling] = useState<NonNullable<PlatformInterval>>('Month');
  const paysByCard = data.provider === 'Stripe' && (data.status === 'Active' || data.status === 'PastDue');
  const checkout = useMutation({
    mutationFn: (planCode: string) => startPlatformCheckout(gymId, { planCode, interval }),
    meta: { handlesErrors: true },
    onSuccess: ({ url }) => {
      void queryClient.invalidateQueries({ queryKey: getGetGymSubscriptionQueryKey(gymId) });
      window.location.assign(url); // Stripe Checkout
    },
  });

  return (
    <section aria-labelledby="plans-title" className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id="plans-title" className="text-lg font-semibold">
          {t('subscription.plans')}
        </h2>
        <div role="radiogroup" aria-label={t('subscription.billing')} className="flex rounded-md border p-0.5">
          {(['Month', 'Year'] as const).map((value) => (
            <button
              key={value}
              type="button"
              role="radio"
              aria-checked={interval === value}
              onClick={() => setBilling(value)}
              className={cn('rounded px-3 py-1 text-sm font-medium', interval === value ? 'bg-primary text-primary-foreground' : 'text-muted-foreground')}
            >
              {t(value === 'Month' ? 'subscription.monthly' : 'subscription.yearly')}
            </button>
          ))}
        </div>
      </div>
      {!data.cardsAvailable && (
        <p className="flex gap-2 text-sm text-muted-foreground">
          <Landmark aria-hidden className="size-4 shrink-0" />
          {t('subscription.noCards')}
        </p>
      )}
      {paysByCard && <p className="text-sm text-muted-foreground">{t('subscription.changeInPortal')}</p>}
      {checkout.isError && <ErrorMessage error={checkout.error} />}
      <ul className="grid gap-4 md:grid-cols-3">
        {plans.map((plan) => {
          const current = plan.code === data.planCode && (paysByCard || data.provider === 'Manual');
          return (
            <li key={plan.code}>
              <Card className={cn('h-full', current && 'border-primary')}>
                <CardHeader>
                  <CardTitle>
                    <h3 className="text-base font-semibold">{plan.name}</h3>
                  </CardTitle>
                </CardHeader>
                <CardContent className="space-y-3">
                  <p>
                    <span className="text-2xl font-bold tabular-nums">{formatMoney(interval === 'Year' ? plan.yearlyPrice : plan.monthlyPrice, language)}</span>
                    <span className="text-sm text-muted-foreground"> {t(interval === 'Year' ? 'subscription.perYear' : 'subscription.perMonth')}</span>
                  </p>
                  {interval === 'Year' && <p className="text-sm text-success-text">{t('subscription.twoMonthsFree')}</p>}
                  <ul className="space-y-1 text-sm">
                    {[
                      plan.maxLocations === null ? t('subscription.unlimitedLocations') : t('subscription.locationsCount', { count: plan.maxLocations }),
                      plan.maxActiveMembers === null ? t('subscription.unlimitedMembers') : t('subscription.membersCount', { count: plan.maxActiveMembers }),
                      plan.smsMonthlyQuota > 0 ? t('subscription.sms', { count: plan.smsMonthlyQuota }) : t('subscription.noSms'),
                      t(`subscription.analytics.${plan.analyticsLevel}`),
                    ].map((line) => (
                      <li key={line} className="flex gap-2">
                        <Check aria-hidden className="mt-0.5 size-4 shrink-0" />
                        {line}
                      </li>
                    ))}
                  </ul>
                  {current ? (
                    <p className="text-sm font-medium">{t('subscription.currentPlan')}</p>
                  ) : (
                    !paysByCard &&
                    data.cardsAvailable && (
                      <Button className="w-full" disabled={checkout.isPending} onClick={() => checkout.mutate(plan.code)}>
                        {t('subscription.choose', { name: plan.name })}
                      </Button>
                    )
                  )}
                </CardContent>
              </Card>
            </li>
          );
        })}
      </ul>
    </section>
  );
}
