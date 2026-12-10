import { useMutation, useQueryClient } from '@tanstack/react-query';
import { TicketPercent } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  createPromoCode,
  getListPromoCodesQueryKey,
  updatePromoCode,
  useGetPlans,
  useListPromoCodes,
  type PromoCodeResponse,
  type PromoDuration,
} from '@liftarena/shared/api';
import { formatDate, formatMoney, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';

/**
 * Promo codes (#35): members type them when buying by card in the app. Percent or amount off the offer's price (never the
 * joining fee), for chosen offers, optionally limited and with an end date. Switched off instead of deleted.
 */
export function PromoCodesPanel({ gymId }: { gymId: string }) {
  const { t } = useTranslation();
  const promos = useListPromoCodes(gymId);
  return (
    <div className="space-y-6">
      <p className="text-sm text-muted-foreground">{t('catalog.promos.hint')}</p>
      <NewPromoCode gymId={gymId} />
      {promos.isPending && <Skeleton className="h-24 w-full" />}
      {promos.isError && <ErrorMessage error={promos.error} onRetry={() => void promos.refetch()} />}
      {promos.data?.length === 0 && <p className="text-sm text-muted-foreground">{t('catalog.promos.none')}</p>}
      {promos.data && promos.data.length > 0 && (
        <ul className="divide-y rounded-lg border">
          {promos.data.map((p) => (
            <PromoRow key={p.id} gymId={gymId} promo={p} />
          ))}
        </ul>
      )}
    </div>
  );
}

function useDiscountText() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  return (p: Pick<PromoCodeResponse, 'percentOff' | 'amountOff' | 'duration' | 'durationMonths'>) => {
    const off = p.percentOff ? `${p.percentOff} %` : p.amountOff ? formatMoney(p.amountOff, language) : '';
    return t(`catalog.promos.durations.${p.duration}`, { off, count: p.durationMonths ?? 0 });
  };
}

function PromoRow({ gymId, promo }: { gymId: string; promo: PromoCodeResponse }) {
  const { t, i18n } = useTranslation();
  const queryClient = useQueryClient();
  const discount = useDiscountText();
  const offers = useGetPlans(gymId);
  const toggle = useMutation({
    mutationFn: () => updatePromoCode(gymId, promo.id, { isActive: !promo.isActive }),
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: getListPromoCodesQueryKey(gymId) }),
  });
  const names = promo.planIds.map((id) => offers.data?.find((o) => o.id === id)?.name).filter(Boolean).join(', ');
  return (
    <li className="flex flex-wrap items-center justify-between gap-3 px-4 py-3">
      <span className="flex items-center gap-3">
        <TicketPercent aria-hidden className="size-5 text-muted-foreground" />
        <span>
          <span className="block font-mono font-semibold">{promo.code}</span>
          <span className="block text-sm text-muted-foreground">
            {discount(promo)} · {names}
          </span>
          <span className="block text-sm text-muted-foreground">
            {promo.maxRedemptions ? t('catalog.promos.usedOf', { used: promo.timesUsed, max: promo.maxRedemptions }) : t('catalog.promos.used', { count: promo.timesUsed })}
            {promo.expiresAt && ` · ${t('catalog.promos.until', { date: formatDate(promo.expiresAt.slice(0, 10), i18n.language as Language) })}`}
          </span>
        </span>
      </span>
      <span className="flex items-center gap-2">
        {!promo.isActive && <Badge variant="neutral">{t('catalog.promos.off')}</Badge>}
        <Button size="sm" variant="outline" disabled={toggle.isPending} onClick={() => toggle.mutate()}>
          {promo.isActive ? t('catalog.promos.switchOff', { code: promo.code }) : t('catalog.promos.switchOn', { code: promo.code })}
        </Button>
      </span>
    </li>
  );
}

function NewPromoCode({ gymId }: { gymId: string }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const offers = useGetPlans(gymId);
  const [code, setCode] = useState('');
  const [kind, setKind] = useState<'percent' | 'amount'>('percent');
  const [value, setValue] = useState('');
  const [duration, setDuration] = useState<NonNullable<PromoDuration>>('Once');
  const [months, setMonths] = useState('3');
  const [limit, setLimit] = useState('');
  const [until, setUntil] = useState('');
  const [planIds, setPlanIds] = useState<string[]>([]);
  const currency = offers.data?.[0]?.price.currency ?? 'MKD';

  const create = useMutation({
    mutationFn: () =>
      createPromoCode(gymId, {
        code,
        percentOff: kind === 'percent' ? Number(value) : null,
        amountOff: kind === 'amount' ? { amount: Math.round(Number(value) * 100), currency } : null, // whole denars in the form
        duration,
        durationMonths: duration === 'Repeating' ? Number(months) : null,
        maxRedemptions: limit ? Number(limit) : null,
        expiresAt: until ? new Date(`${until}T23:59:59`).toISOString() : null,
        planIds,
      }),
    meta: { handlesErrors: true },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: getListPromoCodesQueryKey(gymId) });
      setCode('');
      setValue('');
      setLimit('');
      setUntil('');
      setPlanIds([]);
    },
  });

  const select = 'block h-9 rounded-md border border-input bg-transparent px-3 text-sm';
  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h2 className="text-lg font-semibold">{t('catalog.promos.add')}</h2>
        </CardTitle>
      </CardHeader>
      <CardContent>
        <form
          className="space-y-4"
          onSubmit={(e) => {
            e.preventDefault();
            create.mutate();
          }}
        >
          <div className="flex flex-wrap items-end gap-3">
            <Field id="promo-code" label={t('catalog.promos.code')}>
              <Input id="promo-code" value={code} maxLength={30} className="font-mono uppercase" placeholder="SPRING-20" onChange={(e) => setCode(e.target.value)} />
            </Field>
            <label className="space-y-1 text-sm">
              <span className="font-medium">{t('catalog.promos.discount')}</span>
              <span className="flex gap-2">
                <select aria-label={t('catalog.promos.kind')} className={select} value={kind} onChange={(e) => setKind(e.target.value as 'percent' | 'amount')}>
                  <option value="percent">%</option>
                  <option value="amount">{currency}</option>
                </select>
                <Input aria-label={t('catalog.promos.value')} inputMode="numeric" className="w-24" value={value} onChange={(e) => setValue(e.target.value.replace(/\D/g, ''))} />
              </span>
            </label>
            <label className="space-y-1 text-sm">
              <span className="font-medium">{t('catalog.promos.forHowLong')}</span>
              <select className={select} value={duration} onChange={(e) => setDuration(e.target.value as NonNullable<PromoDuration>)}>
                <option value="Once">{t('catalog.promos.once')}</option>
                <option value="Repeating">{t('catalog.promos.repeating')}</option>
                <option value="Forever">{t('catalog.promos.forever')}</option>
              </select>
            </label>
            {duration === 'Repeating' && (
              <Field id="promo-months" label={t('catalog.promos.months')}>
                <Input id="promo-months" inputMode="numeric" className="w-20" value={months} onChange={(e) => setMonths(e.target.value.replace(/\D/g, ''))} />
              </Field>
            )}
            <Field id="promo-limit" label={t('catalog.promos.limit')}>
              <Input id="promo-limit" inputMode="numeric" className="w-24" placeholder="∞" value={limit} onChange={(e) => setLimit(e.target.value.replace(/\D/g, ''))} />
            </Field>
            <Field id="promo-until" label={t('catalog.promos.lastDay')}>
              <Input id="promo-until" type="date" value={until} onChange={(e) => setUntil(e.target.value)} />
            </Field>
          </div>
          <fieldset className="space-y-2">
            <legend className="text-sm font-medium">{t('catalog.promos.offers')}</legend>
            <div className="flex flex-wrap gap-4">
              {(offers.data ?? []).filter((o) => o.isActive).map((o) => (
                <label key={o.id} className="flex items-center gap-2 text-sm">
                  <input
                    type="checkbox"
                    className="size-4 accent-primary"
                    checked={planIds.includes(o.id)}
                    onChange={(e) => setPlanIds(e.target.checked ? [...planIds, o.id] : planIds.filter((id) => id !== o.id))}
                  />
                  {o.name}
                </label>
              ))}
            </div>
          </fieldset>
          {create.isError && <ErrorMessage error={create.error} />}
          <Button type="submit" disabled={!code.trim() || !value || planIds.length === 0 || create.isPending}>
            {t('catalog.promos.create')}
          </Button>
        </form>
      </CardContent>
    </Card>
  );
}
