import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  cancelMemberPlan,
  freezeMemberPlan,
  undoCancelMemberPlan,
  unfreezeMemberPlan,
  useGetMyPayments,
  useGetMyPlans,
  useGetMyPurchases,
  useGetPublicOffers,
  type MemberPlanResponse,
} from '@liftarena/shared/api';
import { formatDate, formatMoney, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field } from '@/components/form';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { CardCheckout } from '@/portal/CardCheckout';
import { usePortalGym } from '@/portal/usePortalGym';
import { Section } from './common';

const refresh = (client: ReturnType<typeof useQueryClient>) => void client.invalidateQueries({ predicate: (q) => /\/me\/(plans|payments)/.test(String(q.queryKey[0])) });

/**
 * Membership (#208): the member's plans with what's left, cancel at the end of the period (or keep it), freezes, the
 * gym's offers (by card here with Stripe, or in the app or at the reception), and what they paid.
 */
export default function PortalMembership() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { gym, gymId } = usePortalGym();
  const on = { query: { enabled: Boolean(gymId) } };
  const plans = useGetMyPlans(gymId, on);
  const offers = useGetPublicOffers(gym?.slug ?? '', { query: { enabled: Boolean(gym) } });
  const payments = useGetMyPayments(gymId, on);
  const [buying, setBuying] = useState<string | null>(null);
  const purchases = useGetMyPurchases(gymId, on);
  const history = [
    // A refund shows on its payment: "MKD 1,000.00 refunded" (part or all of it), or the whole sale refunded.
    ...(payments.data?.items ?? []).map((p) => ({
      id: p.id, at: p.paidAt, what: p.description, amount: p.amount, method: p.method,
      refunded: p.refundedAmount.amount > 0 ? t('desk.refund.refunded', { amount: formatMoney(p.refundedAmount, language) }) : null,
    })),
    ...(purchases.data ?? []).map((s) => ({
      id: s.id, at: s.soldAt, what: s.lines.map((l) => `${l.quantity} × ${l.name}`).join(', '), amount: s.total, method: s.method,
      refunded: s.status === 'Refunded' ? t('sales.refunded') : null,
    })),
  ].sort((a, b) => b.at.localeCompare(a.at));

  return (
    <div className="space-y-4">
      <h1 className="font-heading text-2xl font-bold">{t('portal.nav.membership')}</h1>
      {plans.isError && <ErrorMessage error={plans.error} onRetry={() => void plans.refetch()} />}
      {plans.isSuccess && plans.data.length === 0 && <p className="text-muted-foreground">{t('portal.noMembership')}</p>}
      <div className="grid gap-4 md:grid-cols-2">
        {(plans.data ?? []).map((plan) => (
          <PlanCard key={plan.id} plan={plan} />
        ))}
      </div>
      <Section title={t('portal.offers')}>
        <p className="text-sm text-muted-foreground">{t('portal.buyWhere')}</p>
        {(offers.data ?? []).map((o) => (
          <div key={o.id} className="space-y-2 border-t pt-2 first:border-t-0 first:pt-0">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <div>
                <p className="font-medium">{o.name}</p>
                {o.description && <p className="text-sm text-muted-foreground">{o.description}</p>}
              </div>
              <div className="flex items-center gap-3">
                <p className="font-semibold">
                  {formatMoney(o.price, language)}
                  {o.interval && <span className="font-normal text-muted-foreground"> {t(`portal.per.${o.interval}`)}</span>}
                </p>
                {buying !== o.id && (
                  <Button size="sm" variant="secondary" onClick={() => setBuying(o.id)}>
                    {t('portal.buyByCard')}
                  </Button>
                )}
              </div>
            </div>
            {buying === o.id && <CardCheckout gymId={gymId} offer={o} onClose={() => setBuying(null)} />}
          </div>
        ))}
      </Section>
      <Section title={t('portal.payments')}>
        {history.length === 0 && <p className="text-muted-foreground">{t('portal.noPayments')}</p>}
        {history.map((h) => (
          <div key={h.id} className="flex flex-wrap justify-between gap-2 border-t pt-2 text-sm first:border-t-0 first:pt-0">
            <span>
              <span className="font-medium">{formatDate(h.at.slice(0, 10), language)}</span> · {h.what}
            </span>
            <span className="tabular-nums">
              {formatMoney(h.amount, language)} <span className="text-muted-foreground">· {t(`sales.methods.${h.method}`, { defaultValue: h.method })}</span>
              {h.refunded && <span className="block text-right text-warning-text">{h.refunded}</span>}
            </span>
          </div>
        ))}
      </Section>
    </div>
  );
}

function PlanCard({ plan }: { plan: MemberPlanResponse }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const client = useQueryClient();
  const { gymId } = usePortalGym();
  const [freezing, setFreezing] = useState(false);
  const [from, setFrom] = useState('');
  const [until, setUntil] = useState('');
  const done = () => (setFreezing(false), refresh(client));
  const cancel = useMutation({ mutationFn: () => cancelMemberPlan(gymId, plan.id, { reason: null }), onSuccess: done });
  const keep = useMutation({ mutationFn: () => undoCancelMemberPlan(gymId, plan.id), onSuccess: done });
  const freeze = useMutation({ mutationFn: () => freezeMemberPlan(gymId, plan.id, { startsOn: from, endsOn: until, reason: null }), onSuccess: done });
  const unfreeze = useMutation({ mutationFn: (freezeId: string) => unfreezeMemberPlan(gymId, plan.id, freezeId), onSuccess: done });
  const running = plan.status !== 'Expired' && plan.status !== 'Cancelled';
  const error = cancel.error ?? keep.error ?? freeze.error ?? unfreeze.error;

  return (
    <Section
      title={plan.planName}
      action={<Badge variant={plan.status === 'Active' ? 'success' : plan.status === 'PastDue' ? 'danger' : 'neutral'}>{t(`portal.status.${plan.status}`)}</Badge>}
    >
      <p className="text-sm text-muted-foreground">
        {formatMoney(plan.price, language)}
        {plan.interval ? ` ${t(`portal.per.${plan.interval}`)}` : ''} ·{' '}
        {t(plan.cancelAtPeriodEnd || plan.billingType === 'OneTime' ? 'portal.endsOn' : 'portal.renewsOn', { date: formatDate(plan.currentPeriodEnd.slice(0, 10), language) })}
      </p>
      {plan.allowances.filter((a) => a.remaining != null).map((a) => (
        <p key={a.serviceId} className="text-sm">
          {a.serviceName}: <span className="font-medium">{t('portal.left', { count: a.remaining ?? 0 })}</span>
        </p>
      ))}
      {plan.freeze && (
        <p className="text-sm">
          {t('portal.frozen', { from: formatDate(plan.freeze.startsOn, language), until: formatDate(plan.freeze.endsOn, language) })}{' '}
          <Button size="sm" variant="ghost" onClick={() => unfreeze.mutate(plan.freeze!.id)}>
            {t('portal.removeFreeze')}
          </Button>
        </p>
      )}
      {error && <ErrorMessage error={error} />}
      {running && plan.billingType === 'Recurring' && (
        <div className="flex flex-wrap gap-2">
          {plan.cancelAtPeriodEnd ? (
            <Button size="sm" variant="secondary" disabled={keep.isPending} onClick={() => keep.mutate()}>
              {t('portal.keep')}
            </Button>
          ) : (
            <Button size="sm" variant="ghost" disabled={cancel.isPending} onClick={() => window.confirm(t('portal.cancelConfirm', { plan: plan.planName })) && cancel.mutate()}>
              {t('portal.cancelAtEnd')}
            </Button>
          )}
          {!plan.freeze && plan.freezeDaysLeft > 0 && (
            <Button size="sm" variant="secondary" onClick={() => setFreezing(!freezing)}>
              {t('portal.freeze')}
            </Button>
          )}
        </div>
      )}
      {freezing && (
        <div className="flex flex-wrap items-end gap-2">
          <Field id={`freeze-from-${plan.id}`} label={t('portal.from')}>
            <Input id={`freeze-from-${plan.id}`} type="date" value={from} onChange={(e) => setFrom(e.target.value)} />
          </Field>
          <Field id={`freeze-until-${plan.id}`} label={t('portal.untilLabel')}>
            <Input id={`freeze-until-${plan.id}`} type="date" value={until} onChange={(e) => setUntil(e.target.value)} />
          </Field>
          <Button size="sm" disabled={!from || !until || freeze.isPending} onClick={() => freeze.mutate()}>
            {t('portal.freezeSave', { days: plan.freezeDaysLeft })}
          </Button>
        </div>
      )}
    </Section>
  );
}
