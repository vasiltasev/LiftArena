import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Landmark } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import {
  adminRecordPlatformPayment,
  getAdminGetGymsQueryKey,
  useAdminGetGyms,
  useGetMe,
  useGetPlatformPlans,
  type AdminGymResponse,
  type PlatformInterval,
} from '@liftarena/shared/api';
import { formatDate, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Select } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';

const day = (instant: string) => instant.slice(0, 10);
const today = () => new Date().toLocaleDateString('sv-SE');

/**
 * Platform admin (#38, minimal): every gym with its LiftArena plan and status, and recording a bank transfer ("paid
 * until"). Only for LiftArena's own staff (the API checks the platform_admin flag on every request).
 */
export default function AdminPage() {
  const { t } = useTranslation();
  const me = useGetMe();
  const isAdmin = me.data?.isPlatformAdmin === true;
  const gyms = useAdminGetGyms({ query: { enabled: isAdmin } });

  return (
    <div className="mx-auto max-w-5xl space-y-6 p-4 sm:p-6">
      <div className="space-y-1">
        <h1 className="font-heading text-2xl font-bold">{t('admin.title')}</h1>
        <p className="text-muted-foreground">{t('admin.hint')}</p>
      </div>
      {me.data && !isAdmin && <p className="text-muted-foreground">{t('admin.notAllowed')}</p>}
      {gyms.isError && <ErrorMessage error={gyms.error} onRetry={() => void gyms.refetch()} />}
      {isAdmin && gyms.isPending && <Skeleton className="h-40 w-full" />}
      {gyms.data && (
        <ul className="divide-y rounded-lg border">
          {gyms.data.map((gym) => (
            <GymRow key={gym.gymId} gym={gym} />
          ))}
        </ul>
      )}
    </div>
  );
}

function GymRow({ gym }: { gym: AdminGymResponse }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const [recording, setRecording] = useState(false);
  const plan = gym.planCode ? t('admin.plan', { plan: gym.planCode, provider: t(`admin.providers.${gym.provider ?? 'Stripe'}`) }) : t('admin.noPlan');
  const until = gym.status === 'Trial' && gym.trialEndsAt ? t('admin.trialUntil', { date: formatDate(day(gym.trialEndsAt), language) })
    : gym.paidUntil ? t('admin.paidUntil', { date: formatDate(day(gym.paidUntil), language) })
    : gym.currentPeriodEnd ? t('admin.periodEnd', { date: formatDate(day(gym.currentPeriodEnd), language) })
    : null;

  return (
    <li className="space-y-3 p-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="space-y-1">
          <p className="font-medium">{gym.name}</p>
          <p className="text-sm text-muted-foreground">
            /g/{gym.slug} · {plan}
            {until && ` · ${until}`}
          </p>
        </div>
        <div className="flex items-center gap-2">
          <Badge variant={gym.status === 'Active' || gym.status === 'Trial' ? 'success' : 'warning'}>{t(`subscription.gymStatuses.${gym.status}`)}</Badge>
          {!recording && (
            <Button size="sm" variant="outline" onClick={() => setRecording(true)}>
              <Landmark aria-hidden />
              {t('admin.recordTransfer')}
              <span className="sr-only">: {gym.name}</span>
            </Button>
          )}
        </div>
      </div>
      {recording && <TransferForm gym={gym} onDone={() => setRecording(false)} />}
    </li>
  );
}

function TransferForm({ gym, onDone }: { gym: AdminGymResponse; onDone: () => void }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const plans = useGetPlatformPlans();
  const [planCode, setPlanCode] = useState(gym.planCode ?? 'starter');
  const [interval, setBilling] = useState<NonNullable<PlatformInterval>>(gym.interval ?? 'Month');
  const [paidUntil, setPaidUntil] = useState('');
  const save = useMutation({
    mutationFn: () => adminRecordPlatformPayment(gym.gymId, { planCode, interval, paidUntil }),
    meta: { handlesErrors: true },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: getAdminGetGymsQueryKey() });
      toast.success(t('admin.recorded', { name: gym.name }));
      onDone();
    },
  });
  const id = (name: string) => `${name}-${gym.gymId}`;

  return (
    <form
      className="grid gap-3 rounded-md border bg-muted/40 p-3 sm:grid-cols-4"
      onSubmit={(e) => {
        e.preventDefault();
        if (paidUntil) save.mutate();
      }}
    >
      <Field id={id('plan')} label={t('admin.planLabel')}>
        <Select id={id('plan')} value={planCode} onChange={(e) => setPlanCode(e.target.value)}>
          {plans.data?.map((p) => (
            <option key={p.code} value={p.code}>
              {p.name}
            </option>
          ))}
        </Select>
      </Field>
      <Field id={id('interval')} label={t('subscription.billing')}>
        <Select id={id('interval')} value={interval} onChange={(e) => setBilling(e.target.value as NonNullable<PlatformInterval>)}>
          <option value="Month">{t('subscription.monthly')}</option>
          <option value="Year">{t('subscription.yearly')}</option>
        </Select>
      </Field>
      <Field id={id('until')} label={t('admin.paidUntilLabel')}>
        <Input id={id('until')} type="date" min={today()} value={paidUntil} onChange={(e) => setPaidUntil(e.target.value)} />
      </Field>
      <div className="flex items-end gap-2">
        <Button type="submit" size="sm" disabled={!paidUntil || save.isPending}>
          {t('common.save')}
        </Button>
        <Button type="button" size="sm" variant="ghost" onClick={onDone}>
          {t('common.cancel')}
        </Button>
      </div>
      {save.isError && (
        <div className="sm:col-span-4">
          <ErrorMessage error={save.error} />
        </div>
      )}
    </form>
  );
}
