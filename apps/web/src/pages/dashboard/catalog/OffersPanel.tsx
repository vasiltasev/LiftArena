import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Archive, Pencil, Plus, RotateCcw } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  archivePlan,
  getGetPlansQueryKey,
  restorePlan,
  useGetGym,
  useGetPlans,
  type EntitlementResponse,
  type PlanResponse,
} from '@liftarena/shared/api';
import { formatMoney, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { OfferForm } from './OfferForm';

/** "Unlimited", "4 per month", "12 in total": how members will read a limit. */
export function useAllowanceText() {
  const { t } = useTranslation();
  return (e: Pick<EntitlementResponse, 'allowanceType' | 'quantity' | 'period'>) =>
    e.allowanceType === 'Unlimited'
      ? t('catalog.unlimited')
      : e.allowanceType === 'Total'
        ? t('catalog.inTotal', { count: e.quantity ?? 0 })
        : t(`catalog.perPeriod.${e.period ?? 'Month'}`, { count: e.quantity ?? 0 });
}

/** Offers (#31): what members buy. Each card says what's included and how much; the builder edits it. */
export function OffersPanel({ gymId, canManage }: { gymId: string; canManage: boolean }) {
  const { t } = useTranslation();
  const [showArchived, setShowArchived] = useState(false);
  const [editing, setEditing] = useState<'new' | string | null>(null);
  const plans = useGetPlans(gymId, { includeArchived: true }, { query: { enabled: Boolean(gymId) } });
  const gym = useGetGym(gymId, { query: { enabled: Boolean(gymId) } });
  const currency = gym.data?.currency.trim() ?? 'MKD';
  const visible = (plans.data ?? []).filter((p) => showArchived || p.isActive);

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <p className="text-sm text-muted-foreground">{t('catalog.offersHint')}</p>
        {canManage && editing === null && (
          <Button onClick={() => setEditing('new')}>
            <Plus aria-hidden />
            {t('catalog.addOffer')}
          </Button>
        )}
      </div>
      {editing === 'new' && (
        <Card>
          <CardContent className="pt-6">
            <OfferForm gymId={gymId} currency={currency} onDone={() => setEditing(null)} />
          </CardContent>
        </Card>
      )}
      {plans.isPending && <Skeleton className="h-40 w-full" />}
      {plans.isError && <ErrorMessage error={plans.error} onRetry={() => void plans.refetch()} />}
      {plans.data?.length === 0 && editing === null && <p className="text-muted-foreground">{t('catalog.noOffers')}</p>}
      <ul className="grid gap-3 md:grid-cols-2">
        {visible.map((plan) =>
          editing === plan.id ? (
            <li key={plan.id} className="md:col-span-2">
              <Card>
                <CardContent className="pt-6">
                  <OfferForm gymId={gymId} currency={currency} plan={plan} onDone={() => setEditing(null)} />
                </CardContent>
              </Card>
            </li>
          ) : (
            <OfferCard key={plan.id} gymId={gymId} plan={plan} canManage={canManage && editing === null} onEdit={() => setEditing(plan.id)} />
          ),
        )}
      </ul>
      {plans.data?.some((p) => !p.isActive) && (
        <label className="flex items-center gap-2 text-sm text-muted-foreground">
          <input type="checkbox" className="size-4 accent-primary" checked={showArchived} onChange={(e) => setShowArchived(e.target.checked)} />
          {t('catalog.showArchived')}
        </label>
      )}
    </div>
  );
}

function OfferCard({ gymId, plan, canManage, onEdit }: { gymId: string; plan: PlanResponse; canManage: boolean; onEdit: () => void }) {
  const { t, i18n } = useTranslation();
  const queryClient = useQueryClient();
  const allowance = useAllowanceText();
  const refresh = () => void queryClient.invalidateQueries({ queryKey: getGetPlansQueryKey(gymId) });
  const archive = useMutation({ mutationFn: () => archivePlan(gymId, plan.id), onSuccess: refresh });
  const restore = useMutation({ mutationFn: () => restorePlan(gymId, plan.id), meta: { handlesErrors: true }, onSuccess: refresh });
  const language = i18n.language as Language;

  return (
    <li className="flex flex-col gap-3 rounded-lg border bg-surface p-4">
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <p className="font-heading text-lg font-semibold">{plan.name}</p>
          <p className="text-sm text-muted-foreground">
            {plan.billingType === 'Recurring'
              ? t(plan.interval === 'Year' ? 'catalog.perYear' : 'catalog.perMonth', { price: formatMoney(plan.price, language) })
              : t('catalog.oneTimeFor', { price: formatMoney(plan.price, language), count: plan.validityDays ?? 0 })}
          </p>
        </div>
        {!plan.isActive && <Badge variant="warning">{t('catalog.archived')}</Badge>}
      </div>
      <ul className="space-y-1 text-sm">
        {plan.entitlements.map((e) => (
          <li key={e.serviceId} className="flex justify-between gap-3">
            <span>{e.serviceName}</span>
            <span className="text-muted-foreground">{allowance(e)}</span>
          </li>
        ))}
      </ul>
      <div className="flex flex-wrap gap-1 text-xs">
        {plan.locationAccess === 'SelectedLocations' && <Badge variant="neutral">{t('catalog.someLocations', { count: plan.locationIds.length })}</Badge>}
        {plan.minimumCommitmentMonths > 0 && <Badge variant="neutral">{t('catalog.commitmentBadge', { count: plan.minimumCommitmentMonths })}</Badge>}
        {plan.joiningFee.amount > 0 && <Badge variant="neutral">{t('catalog.joiningFeeBadge', { price: formatMoney(plan.joiningFee, language) })}</Badge>}
      </div>
      {restore.isError && <ErrorMessage error={restore.error} />}
      {canManage && (
        <div className="mt-auto flex gap-1 border-t pt-3">
          {plan.isActive ? (
            <>
              <Button variant="ghost" size="sm" onClick={onEdit}>
                <Pencil aria-hidden />
                {t('staff.edit')}
                <span className="sr-only">: {plan.name}</span>
              </Button>
              <Button variant="ghost" size="sm" disabled={archive.isPending} onClick={() => archive.mutate()}>
                <Archive aria-hidden />
                {t('catalog.archive')}
                <span className="sr-only">: {plan.name}</span>
              </Button>
            </>
          ) : (
            <Button variant="ghost" size="sm" disabled={restore.isPending} onClick={() => restore.mutate()}>
              <RotateCcw aria-hidden />
              {t('catalog.restore')}
              <span className="sr-only">: {plan.name}</span>
            </Button>
          )}
        </div>
      )}
    </li>
  );
}
