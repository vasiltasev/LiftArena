import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ArrowLeftRight, Banknote, CreditCard, Plus, RotateCw, Undo2, Unlock } from 'lucide-react';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import {
  getGetMemberPlansQueryKey,
  getGetPaymentsQueryKey,
  overrideCommitment,
  reassignTrainer,
  refundPayment,
  renewPlan,
  sellPlan,
  useGetMemberPlans,
  useGetPayments,
  useGetPlans,
  useGetTrainers,
  type MemberPlanResponse,
  type PaymentMethod,
  type PaymentResponse,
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
import { useGymAccess } from '@/gym/useGymAccess';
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
 * The first day a new plan of the same offer can start after a running one (YYYY-MM-DD, browser = gym time zone). The
 * API refuses a start whose local midnight comes before the old plan's end, so a plan ending exactly at midnight can be
 * followed that same day, and one ending during the day only from the next day.
 */
function firstDayAfter(endIso: string) {
  const end = new Date(endIso);
  const endsAtMidnight = end.getHours() === 0 && end.getMinutes() === 0 && end.getSeconds() === 0 && end.getMilliseconds() === 0;
  const day = new Date(end.getFullYear(), end.getMonth(), end.getDate() + (endsAtMidnight ? 0 : 1));
  return day.toLocaleDateString('sv-SE');
}

/**
 * A member's plans at the desk (#32, #33): what they have, what's left, Renew for plans paid at the desk, Sell offer,
 * and their payments. #36 adds what happened to a plan (ending, frozen, payment overdue), "allow early cancellation" for
 * Owners and Managers during a minimum commitment, and refunds. Every sale and renewal sends an Idempotency-Key made when the form opens, so a double click or a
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
  const access = useGymAccess();
  const [renewing, setRenewing] = useState(false);
  const [overriding, setOverriding] = useState(false);
  const [reassigning, setReassigning] = useState(false);
  const renewable = canRenew && plan.billingType === 'Recurring' && plan.provider === 'Manual' && plan.status !== 'Cancelled';
  const running = plan.status === 'Active' || plan.status === 'PastDue' || plan.status === 'Frozen';
  const committed = running && Boolean(plan.commitmentEndsAt && plan.commitmentEndsAt > plan.currentPeriodEnd);
  const day = (iso: string) => formatDate(iso.slice(0, 10), language);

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
      {plan.trainerGymUserId && (
        <div className="flex flex-wrap items-center gap-2 text-sm">
          <span>{t('desk.trainerOf', { name: plan.trainerName ?? '' })}</span>
          {plan.nextTrainerGymUserId && plan.trainerChangesAt && (
            <span className="text-muted-foreground">{t('desk.trainerChange', { name: plan.nextTrainerName ?? '', date: day(plan.trainerChangesAt) })}</span>
          )}
          {running && access.can('Trainers.Reassign') && !reassigning && (
            <Button variant="outline" size="sm" onClick={() => setReassigning(true)}>
              <ArrowLeftRight aria-hidden />
              {t('desk.reassign')}
            </Button>
          )}
        </div>
      )}
      {reassigning && <ReassignForm gymId={gymId} plan={plan} onDone={() => setReassigning(false)} />}
      {(plan.cancelAtPeriodEnd || plan.freeze || committed) && (
        <ul className="space-y-0.5 text-sm">
          {plan.cancelAtPeriodEnd && running && (
            <li>
              {t('desk.lifecycle.ending', { date: day(plan.currentPeriodEnd) })}
              {plan.cancellationReason && <span className="text-muted-foreground"> · “{plan.cancellationReason}”</span>}
            </li>
          )}
          {plan.freeze && <li>{t('desk.lifecycle.frozen', { from: formatDate(plan.freeze.startsOn, language), to: formatDate(plan.freeze.endsOn, language) })}</li>}
          {committed && plan.commitmentEndsAt && (
            <li className="flex flex-wrap items-center gap-2">
              <span>
                {t(plan.commitmentOverridden ? 'desk.lifecycle.commitmentOverridden' : 'desk.lifecycle.commitment', { date: day(plan.commitmentEndsAt) })}
              </span>
              {!plan.commitmentOverridden && access.can('Commitment.Override') && !overriding && (
                <Button variant="outline" size="sm" onClick={() => setOverriding(true)}>
                  <Unlock aria-hidden />
                  {t('desk.lifecycle.allowCancel')}
                </Button>
              )}
            </li>
          )}
        </ul>
      )}
      {overriding && <OverrideForm gymId={gymId} plan={plan} onDone={() => setOverriding(false)} />}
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
  const [trainerId, setTrainerId] = useState('');
  const key = useMemo(() => crypto.randomUUID(), []); // one key per open form: retries of this sale reuse it
  const refresh = useRefresh(gymId, gymUserId);
  const offer: PlanResponse | undefined = offers.data?.find((o) => o.id === planId);
  // Semi-personal training (#37): the desk chooses the trainer with the member; full trainers can't be chosen.
  const needsTrainer = Boolean(offer?.entitlements.some((e) => e.serviceKind === 'SemiPersonal'));
  const trainers = useGetTrainers(gymId, { availableOn: startsOn }, { query: { enabled: needsTrainer } });
  // The API charges the joining fee only the first time this person buys this offer.
  const joiningFee = offer && offer.joiningFee.amount > 0 && owned.every((p) => p.planId !== offer.id) ? offer.joiningFee : null;
  const total = offer ? { amount: offer.price.amount + (joiningFee?.amount ?? 0), currency: offer.price.currency } : null;
  // A member who already has this offer running can buy the next one ahead (e.g. paying for next month now).
  const runningEnd = offer
    ? owned
        .filter((p) => p.planId === offer.id && p.status !== 'Cancelled' && p.status !== 'Expired')
        .map((p) => p.currentPeriodEnd)
        .sort()
        .at(-1)
    : undefined;
  const nextStart = runningEnd ? firstDayAfter(runningEnd) : null;

  const sell = useMutation({
    mutationFn: () => sellPlan(
        gymId,
        gymUserId,
        { planId, method, startsOn: startsOn === today() ? null : startsOn, trainerGymUserId: needsTrainer ? trainerId : null },
        { headers: { 'Idempotency-Key': key } },
      ),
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
        if (offer && (!needsTrainer || trainerId)) sell.mutate();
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
        <div className="space-y-1">
          <Field id="sell-start" label={t('desk.startsOn')}>
            <Input id="sell-start" type="date" min={today()} value={startsOn} onChange={(e) => setStartsOn(e.target.value || today())} />
          </Field>
          {nextStart && nextStart > today() && nextStart !== startsOn && (
            <Button type="button" variant="link" size="sm" className="h-auto px-0" onClick={() => setStartsOn(nextStart)}>
              {t('desk.startsAfterCurrent', { date: formatDate(nextStart, language) })}
            </Button>
          )}
        </div>
      </div>
      {needsTrainer && (
        <Field id="sell-trainer" label={t('desk.trainer')}>
          <Select id="sell-trainer" value={trainerId} onChange={(e) => setTrainerId(e.target.value)}>
            <option value="">—</option>
            {trainers.data?.map((tr) => (
              <option key={tr.gymUserId} value={tr.gymUserId} disabled={!tr.available}>
                {`${tr.firstName} ${tr.lastName} · ${t(tr.available ? 'desk.trainerLoad' : 'desk.trainerFull', { clients: tr.clients, max: tr.maxClients })}`}
              </option>
            ))}
          </Select>
        </Field>
      )}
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
        <Button type="submit" disabled={!offer || (needsTrainer && !trainerId) || sell.isPending}>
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

/** Owners and Managers let a member cancel before the minimum commitment ends; the reason is kept on the plan. */
/**
 * A manager moves a semi-personal member to another trainer now (#130), e.g. when a trainer leaves: a reason is required
 * and kept; a change the member had planned for the renewal is replaced. Trainers without room today are disabled.
 */
function ReassignForm({ gymId, plan, onDone }: { gymId: string; plan: MemberPlanResponse; onDone: () => void }) {
  const { t } = useTranslation();
  const [today] = useState(() => new Date().toISOString().slice(0, 10));
  const trainers = useGetTrainers(gymId, { availableOn: today });
  const [trainer, setTrainer] = useState('');
  const [reason, setReason] = useState('');
  const refresh = useRefresh(gymId, plan.gymUserId);
  const save = useMutation({
    mutationFn: () => reassignTrainer(gymId, plan.id, { trainerGymUserId: trainer, reason: reason.trim() }),
    meta: { handlesErrors: true },
    onSuccess: () => {
      refresh();
      toast.success(t('desk.reassigned'));
      onDone();
    },
  });
  const options = (trainers.data ?? []).filter((x) => x.gymUserId !== plan.trainerGymUserId);
  return (
    <form
      className="space-y-3 border-t pt-3"
      onSubmit={(e) => {
        e.preventDefault();
        if (trainer && reason.trim()) save.mutate();
      }}
    >
      <p className="text-sm text-muted-foreground">{t('desk.reassignHint')}</p>
      <Field id={`reassign-trainer-${plan.id}`} label={t('desk.newTrainer')}>
        <Select id={`reassign-trainer-${plan.id}`} value={trainer} onChange={(e) => setTrainer(e.target.value)}>
          <option value="">{t('desk.chooseTrainer')}</option>
          {options.map((x) => (
            <option key={x.gymUserId} value={x.gymUserId} disabled={!x.available}>
              {`${x.firstName} ${x.lastName}`.trim()} ({x.clients}/{x.maxClients})
            </option>
          ))}
        </Select>
      </Field>
      <Field id={`reassign-reason-${plan.id}`} label={t('desk.lifecycle.reason')}>
        <Input id={`reassign-reason-${plan.id}`} value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
      </Field>
      {save.isError && <ErrorMessage error={save.error} />}
      <div className="flex gap-2">
        <Button size="sm" type="submit" disabled={!trainer || !reason.trim() || save.isPending}>
          {t('desk.reassignConfirm')}
        </Button>
        <Button size="sm" type="button" variant="ghost" onClick={onDone}>
          {t('common.cancel')}
        </Button>
      </div>
    </form>
  );
}

function OverrideForm({ gymId, plan, onDone }: { gymId: string; plan: MemberPlanResponse; onDone: () => void }) {
  const { t } = useTranslation();
  const [reason, setReason] = useState('');
  const refresh = useRefresh(gymId, plan.gymUserId);
  const save = useMutation({
    mutationFn: () => overrideCommitment(gymId, plan.id, { reason: reason.trim() }),
    meta: { handlesErrors: true },
    onSuccess: () => {
      refresh();
      toast.success(t('desk.lifecycle.allowed'));
      onDone();
    },
  });
  return (
    <form
      className="space-y-3 border-t pt-3"
      onSubmit={(e) => {
        e.preventDefault();
        if (reason.trim()) save.mutate();
      }}
    >
      <p className="text-sm text-muted-foreground">{t('desk.lifecycle.allowHint')}</p>
      <Field id={`override-${plan.id}`} label={t('desk.lifecycle.reason')}>
        <Input id={`override-${plan.id}`} value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
      </Field>
      {save.isError && <ErrorMessage error={save.error} />}
      <div className="flex gap-2">
        <Button size="sm" type="submit" disabled={!reason.trim() || save.isPending}>
          {t('desk.lifecycle.allowConfirm', { plan: plan.planName })}
        </Button>
        <Button size="sm" type="button" variant="ghost" onClick={onDone}>
          {t('common.cancel')}
        </Button>
      </div>
    </form>
  );
}

/**
 * A refund (Owners, Managers): all or part of what's left, in whole denars. Cards go back through Stripe; cash is handed
 * back and recorded. One Idempotency-Key per open form, so a double click refunds once.
 */
function RefundForm({ gymId, payment, onDone }: { gymId: string; payment: PaymentResponse; onDone: () => void }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const left = payment.amount.amount - payment.refundedAmount.amount;
  const [denars, setDenars] = useState(String(Math.floor(left / 100)));
  const [reason, setReason] = useState('');
  const key = useMemo(() => crypto.randomUUID(), []);
  const refresh = useRefresh(gymId, payment.gymUserId);
  const amount = Math.round(Number(denars) * 100);
  const valid = Number.isFinite(amount) && amount > 0 && amount <= left;
  const money = { amount: valid ? amount : 0, currency: payment.amount.currency };
  const refund = useMutation({
    mutationFn: () => refundPayment(gymId, payment.id, { amount: money, reason: reason.trim() || null }, { headers: { 'Idempotency-Key': key } }),
    meta: { handlesErrors: true },
    onSuccess: () => {
      refresh();
      toast.success(t('desk.refund.done', { amount: formatMoney(money, language) }));
      onDone();
    },
  });
  return (
    <form
      className="w-full space-y-3 rounded-md border bg-muted/40 p-3"
      onSubmit={(e) => {
        e.preventDefault();
        if (valid) refund.mutate();
      }}
    >
      <p className="text-sm text-muted-foreground">{t(payment.method === 'Card' || payment.method === 'CardOnFile' ? 'desk.refund.card' : 'desk.refund.cash')}</p>
      <div className="grid gap-3 sm:grid-cols-2">
        <Field id={`refund-amount-${payment.id}`} label={t('desk.refund.amount', { max: formatMoney({ amount: left, currency: payment.amount.currency }, language) })}>
          <Input id={`refund-amount-${payment.id}`} type="number" inputMode="numeric" min={1} step={1} value={denars} onChange={(e) => setDenars(e.target.value)} />
        </Field>
        <Field id={`refund-reason-${payment.id}`} label={t('desk.refund.reason')}>
          <Input id={`refund-reason-${payment.id}`} value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
        </Field>
      </div>
      {refund.isError && <ErrorMessage error={refund.error} />}
      <div className="flex gap-2">
        <Button size="sm" type="submit" disabled={!valid || refund.isPending}>
          {t('desk.refund.confirm', { amount: formatMoney(money, language) })}
        </Button>
        <Button size="sm" type="button" variant="ghost" onClick={onDone}>
          {t('common.cancel')}
        </Button>
      </div>
    </form>
  );
}

function MemberPayments({ gymId, gymUserId }: { gymId: string; gymUserId: string }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const payments = useGetPayments(gymId, { gymUserId, pageSize: 10 }, { query: { enabled: Boolean(gymId) } });
  const canRefund = useGymAccess().can('Payments.Refund');
  const [refunding, setRefunding] = useState<string | null>(null);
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
            <span className="flex items-center gap-2">
              {payment.refundedAmount.amount > 0 && (
                <span className="text-muted-foreground">{t('desk.refund.refunded', { amount: formatMoney(payment.refundedAmount, language) })}</span>
              )}
              <span className="tabular-nums">{formatMoney(payment.amount, language)}</span>
              {canRefund && (payment.status === 'Succeeded' || payment.status === 'PartiallyRefunded') && refunding !== payment.id && (
                <Button variant="outline" size="sm" onClick={() => setRefunding(payment.id)}>
                  <Undo2 aria-hidden />
                  {t('desk.refund.action')}
                  <span className="sr-only">: {payment.description}</span>
                </Button>
              )}
            </span>
            {refunding === payment.id && <RefundForm gymId={gymId} payment={payment} onDone={() => setRefunding(null)} />}
          </li>
        ))}
      </ul>
    </section>
  );
}
