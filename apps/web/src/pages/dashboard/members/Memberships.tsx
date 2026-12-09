import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Banknote, CreditCard, Plus, RotateCw } from 'lucide-react';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import {
  getGetMemberPlansQueryKey,
  getGetPaymentsQueryKey,
  renewPlan,
  sellPlan,
  useGetMemberPlans,
  useGetPayments,
  useGetPlans,
  type MemberPlanResponse,
  type PaymentMethod,
  type PlanResponse,
} from '@liftarena/shared/api';
import { formatDate, formatMoney, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Select } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { useAllowanceText } from '@/pages/dashboard/catalog/OffersPanel';

type DeskMethod = Extract<PaymentMethod, 'Cash' | 'BankTransfer'>;

const statusVariant: Record<string, 'success' | 'warning' | 'danger' | 'neutral'> = {
  Active: 'success',
  PastDue: 'warning',
  Frozen: 'neutral',
  Cancelled: 'neutral',
  Expired: 'neutral',
};

/** Today in the browser's time zone as YYYY-MM-DD (the desk is at the gym). */
const today = () => new Date().toLocaleDateString('sv-SE');

/**
 * A member's plans at the desk (#32, #33): what they have, what's left, Renew for plans paid at the desk, Sell offer,
 * and their payments. Every sale and renewal sends an Idempotency-Key made when the form opens, so a double click or a
 * retry after a lost answer sells once.
 */
export function Memberships({ gymId, gymUserId, canSell }: { gymId: string; gymUserId: string; canSell: boolean }) {
  const { t } = useTranslation();
  const [selling, setSelling] = useState(false);
  const plans = useGetMemberPlans(gymId, gymUserId, { query: { enabled: Boolean(gymId) } });

  return (
    <Card>
      <CardHeader className="flex flex-row flex-wrap items-center justify-between gap-3 space-y-0">
        <CardTitle>
          <h2 className="text-lg font-semibold">{t('members.plans')}</h2>
        </CardTitle>
        {canSell && !selling && (
          <Button size="sm" onClick={() => setSelling(true)}>
            <Plus aria-hidden />
            {t('desk.sell')}
          </Button>
        )}
      </CardHeader>
      <CardContent className="space-y-4">
        {selling && <SellForm gymId={gymId} gymUserId={gymUserId} owned={plans.data ?? []} onDone={() => setSelling(false)} />}
        {plans.isPending && <Skeleton className="h-24 w-full" />}
        {plans.isError && <ErrorMessage error={plans.error} onRetry={() => void plans.refetch()} />}
        {plans.data?.length === 0 && !selling && <p className="text-sm text-muted-foreground">{t('desk.noPlans')}</p>}
        <ul className="space-y-3">
          {plans.data?.map((plan) => (
            <PlanRow key={plan.id} gymId={gymId} plan={plan} canRenew={canSell} />
          ))}
        </ul>
        {canSell && <MemberPayments gymId={gymId} gymUserId={gymUserId} />}
      </CardContent>
    </Card>
  );
}

function PlanRow({ gymId, plan, canRenew }: { gymId: string; plan: MemberPlanResponse; canRenew: boolean }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const allowance = useAllowanceText();
  const [renewing, setRenewing] = useState(false);
  const renewable = canRenew && plan.billingType === 'Recurring' && plan.provider === 'Manual' && plan.status !== 'Cancelled';

  return (
    <li className="space-y-2 rounded-lg border p-3">
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div>
          <p className="font-medium">{plan.planName}</p>
          <p className="text-sm text-muted-foreground">
            {t(plan.status === 'Expired' ? 'desk.endedOn' : 'desk.validUntil', { date: formatDate(plan.currentPeriodEnd.slice(0, 10), language) })}
            {' · '}
            {formatMoney(plan.price, language)}
          </p>
        </div>
        <div className="flex items-center gap-2">
          <Badge variant={statusVariant[plan.status] ?? 'neutral'}>{t(`desk.statuses.${plan.status}`)}</Badge>
          {renewable && !renewing && (
            <Button variant="outline" size="sm" onClick={() => setRenewing(true)}>
              <RotateCw aria-hidden />
              {t('desk.renew')}
              <span className="sr-only">: {plan.planName}</span>
            </Button>
          )}
        </div>
      </div>
      <ul className="space-y-0.5 text-sm">
        {plan.allowances.map((a) => (
          <li key={a.serviceId} className="flex justify-between gap-3">
            <span>{a.serviceName}</span>
            <span className="text-muted-foreground">
              {a.remaining === null || a.remaining === undefined ? allowance(a) : t('desk.left', { count: a.remaining, limit: allowance(a) })}
            </span>
          </li>
        ))}
      </ul>
      {renewing && <RenewForm gymId={gymId} plan={plan} onDone={() => setRenewing(false)} />}
    </li>
  );
}

function MethodChoice({ value, onChange }: { value: DeskMethod; onChange: (m: DeskMethod) => void }) {
  const { t } = useTranslation();
  return (
    <fieldset className="space-y-2">
      <legend className="text-sm font-medium">{t('desk.method')}</legend>
      <div className="flex flex-wrap gap-4">
        {(['Cash', 'BankTransfer'] as const).map((m) => (
          <label key={m} className="flex items-center gap-2 text-sm">
            <input type="radio" name="payment-method" className="size-4 accent-primary" checked={value === m} onChange={() => onChange(m)} />
            {m === 'Cash' ? <Banknote aria-hidden className="size-4" /> : <CreditCard aria-hidden className="size-4" />}
            {t(`desk.methods.${m}`)}
          </label>
        ))}
      </div>
    </fieldset>
  );
}

function useRefresh(gymId: string, gymUserId: string) {
  const queryClient = useQueryClient();
  return () => {
    void queryClient.invalidateQueries({ queryKey: getGetMemberPlansQueryKey(gymId, gymUserId) });
    void queryClient.invalidateQueries({ queryKey: getGetPaymentsQueryKey(gymId) });
  };
}

function SellForm({ gymId, gymUserId, owned, onDone }: { gymId: string; gymUserId: string; owned: MemberPlanResponse[]; onDone: () => void }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const offers = useGetPlans(gymId, undefined, { query: { enabled: Boolean(gymId) } });
  const [planId, setPlanId] = useState('');
  const [method, setMethod] = useState<DeskMethod>('Cash');
  const [startsOn, setStartsOn] = useState(today());
  const key = useMemo(() => crypto.randomUUID(), []); // one key per open form: retries of this sale reuse it
  const refresh = useRefresh(gymId, gymUserId);
  const offer: PlanResponse | undefined = offers.data?.find((o) => o.id === planId);
  // The API charges the joining fee only the first time this person buys this offer.
  const joiningFee = offer && offer.joiningFee.amount > 0 && owned.every((p) => p.planId !== offer.id) ? offer.joiningFee : null;
  const total = offer ? { amount: offer.price.amount + (joiningFee?.amount ?? 0), currency: offer.price.currency } : null;

  const sell = useMutation({
    mutationFn: () => sellPlan(gymId, gymUserId, { planId, method, startsOn: startsOn === today() ? null : startsOn }, { headers: { 'Idempotency-Key': key } }),
    meta: { handlesErrors: true },
    onSuccess: (sale) => {
      refresh();
      toast.success(t('desk.sold', { total: formatMoney(sale.total, language) }));
      onDone();
    },
  });

  return (
    <form
      className="space-y-4 rounded-lg border bg-muted/40 p-4"
      onSubmit={(e) => {
        e.preventDefault();
        if (offer) sell.mutate();
      }}
    >
      <div className="grid gap-4 sm:grid-cols-2">
        <Field id="sell-offer" label={t('desk.offer')}>
          <Select id="sell-offer" value={planId} onChange={(e) => setPlanId(e.target.value)}>
            <option value="">—</option>
            {offers.data?.map((o) => (
              <option key={o.id} value={o.id}>
                {o.name} · {formatMoney(o.price, language)}
              </option>
            ))}
          </Select>
        </Field>
        <Field id="sell-start" label={t('desk.startsOn')}>
          <Input id="sell-start" type="date" min={today()} value={startsOn} onChange={(e) => setStartsOn(e.target.value || today())} />
        </Field>
      </div>
      <MethodChoice value={method} onChange={setMethod} />
      {offer && total && (
        <dl className="space-y-1 rounded-md border bg-surface p-3 text-sm" aria-label={t('desk.summary')}>
          <div className="flex justify-between">
            <dt>{offer.name}</dt>
            <dd className="tabular-nums">{formatMoney(offer.price, language)}</dd>
          </div>
          {joiningFee && (
            <div className="flex justify-between">
              <dt>{t('desk.joiningFee')}</dt>
              <dd className="tabular-nums">{formatMoney(joiningFee, language)}</dd>
            </div>
          )}
          <div className="flex justify-between border-t pt-1 font-semibold">
            <dt>{t('desk.total')}</dt>
            <dd className="tabular-nums">{formatMoney(total, language)}</dd>
          </div>
        </dl>
      )}
      {sell.isError && <ErrorMessage error={sell.error} />}
      <div className="flex gap-2">
        <Button type="submit" disabled={!offer || sell.isPending}>
          {total ? t('desk.takePayment', { total: formatMoney(total, language) }) : t('desk.sell')}
        </Button>
        <Button type="button" variant="ghost" onClick={onDone}>
          {t('common.cancel')}
        </Button>
      </div>
    </form>
  );
}

function RenewForm({ gymId, plan, onDone }: { gymId: string; plan: MemberPlanResponse; onDone: () => void }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const [method, setMethod] = useState<DeskMethod>('Cash');
  const key = useMemo(() => crypto.randomUUID(), []);
  const refresh = useRefresh(gymId, plan.gymUserId);
  const renew = useMutation({
    mutationFn: () => renewPlan(gymId, plan.id, { method }, { headers: { 'Idempotency-Key': key } }),
    meta: { handlesErrors: true },
    onSuccess: () => {
      refresh();
      toast.success(t('desk.renewed'));
      onDone();
    },
  });
  return (
    <div className="space-y-3 border-t pt-3">
      <MethodChoice value={method} onChange={setMethod} />
      {renew.isError && <ErrorMessage error={renew.error} />}
      <div className="flex gap-2">
        <Button size="sm" disabled={renew.isPending} onClick={() => renew.mutate()}>
          {t('desk.takePayment', { total: formatMoney(plan.price, language) })}
        </Button>
        <Button size="sm" variant="ghost" onClick={onDone}>
          {t('common.cancel')}
        </Button>
      </div>
    </div>
  );
}

function MemberPayments({ gymId, gymUserId }: { gymId: string; gymUserId: string }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const payments = useGetPayments(gymId, { gymUserId, pageSize: 10 }, { query: { enabled: Boolean(gymId) } });
  if (!payments.data || payments.data.items.length === 0) {
    return null;
  }
  return (
    <section className="space-y-2 border-t pt-4">
      <h3 className="text-sm font-semibold">{t('desk.payments')}</h3>
      <ul className="divide-y text-sm">
        {payments.data.items.map(({ payment, recordedByName }) => (
          <li key={payment.id} className="flex flex-wrap justify-between gap-2 py-1.5">
            <span>
              {formatDate(payment.paidAt.slice(0, 10), language)} · {payment.description}
              <span className="text-muted-foreground"> · {t(`desk.methods.${payment.method}`)}{recordedByName ? ` · ${recordedByName}` : ''}</span>
            </span>
            <span className="tabular-nums">{formatMoney(payment.amount, language)}</span>
          </li>
        ))}
      </ul>
    </section>
  );
}
