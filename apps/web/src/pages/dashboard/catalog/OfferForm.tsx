import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ChevronDown, Plus, X } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import {
  ApiError,
  createPlan,
  getGetPlansQueryKey,
  updatePlan,
  useGetLocations,
  useGetServices,
  type AllowancePeriod,
  type AllowanceType,
  type BillingInterval,
  type BillingType,
  type PlanRequest,
  type PlanResponse,
} from '@liftarena/shared/api';
import { errorKey } from '@liftarena/shared/i18n';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Select } from '@/components/form';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { LocationChoice } from '@/pages/dashboard/staff/InviteStaff';

interface Row {
  serviceId: string;
  allowanceType: AllowanceType;
  quantity: string;
  period: NonNullable<AllowancePeriod>;
}

/** Whole denars on screen, minor units in the API (MKD prices have no deni in practice). */
const toMinor = (whole: string) => Math.round(Number(whole) * 100);
const toWhole = (minor: number) => String(Math.round(minor / 100));
const isWholeNumber = (value: string, max: number) => /^\d+$/.test(value) && Number(value) <= max;

/**
 * The offer builder (#31). Kept simple on purpose: name, type, price, the services with their limits, where it's valid.
 * Commitment, freezes and a joining fee hide under "More options". Saving an existing offer sends its version as
 * If-Match, so two people editing at once can't overwrite each other.
 */
export function OfferForm({ gymId, currency, plan, onDone }: { gymId: string; currency: string; plan?: PlanResponse; onDone: () => void }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const services = (useGetServices(gymId, undefined, { query: { enabled: Boolean(gymId) } }).data ?? []).filter((s) => s.isActive);
  const locations = (useGetLocations(gymId, { query: { enabled: Boolean(gymId) } }).data ?? []).filter((l) => l.isActive);

  const [name, setName] = useState(plan?.name ?? '');
  const [description, setDescription] = useState(plan?.description ?? '');
  const [type, setType] = useState<BillingType>(plan?.billingType ?? 'Recurring');
  const [interval, setInterval] = useState<NonNullable<BillingInterval>>(plan?.interval ?? 'Month');
  const [validity, setValidity] = useState(String(plan?.validityDays ?? 30));
  const [price, setPrice] = useState(plan ? toWhole(plan.price.amount) : '');
  const [allLocations, setAllLocations] = useState(plan?.locationAccess !== 'SelectedLocations');
  const [locationIds, setLocationIds] = useState<string[]>(plan?.locationIds ?? []);
  const [rows, setRows] = useState<Row[]>(
    plan?.entitlements.map((e) => ({ serviceId: e.serviceId, allowanceType: e.allowanceType, quantity: String(e.quantity ?? 1), period: e.period ?? 'Month' })) ?? [],
  );
  const [more, setMore] = useState(Boolean(plan && (plan.minimumCommitmentMonths || plan.maxFreezeDaysPerYear || plan.joiningFee.amount)));
  const [commitment, setCommitment] = useState(String(plan?.minimumCommitmentMonths ?? 0));
  const [freeze, setFreeze] = useState(String(plan?.maxFreezeDaysPerYear ?? 0));
  const [joiningFee, setJoiningFee] = useState(plan ? toWhole(plan.joiningFee.amount) : '0');
  const [tried, setTried] = useState(false);

  const errors: Record<string, string | undefined> = {
    name: name.trim() ? undefined : 'common.required',
    price: isWholeNumber(price, 100_000_000) ? undefined : 'billing.price_invalid',
    validity: type === 'OneTime' && !(isWholeNumber(validity, 730) && +validity >= 1) ? 'billing.validity_invalid' : undefined,
    rows:
      rows.length === 0
        ? 'billing.entitlements_required'
        : rows.some((r) => r.allowanceType !== 'Unlimited' && !(isWholeNumber(r.quantity, 1000) && +r.quantity >= 1))
          ? 'billing.entitlement_invalid'
          : undefined,
    locations: !allLocations && locationIds.length === 0 ? 'billing.locations_required' : undefined,
    commitment: isWholeNumber(commitment, 36) ? undefined : 'billing.commitment_invalid',
    freeze: isWholeNumber(freeze, 365) ? undefined : 'billing.freeze_invalid',
    joiningFee: isWholeNumber(joiningFee, 100_000_000) ? undefined : 'billing.price_invalid',
  };
  const shown = (key: string) => (tried && errors[key] ? { type: 'invalid', message: errors[key]! } : undefined);

  const body = (): PlanRequest => ({
    name,
    description: description || null,
    price: { amount: toMinor(price), currency },
    billingType: type,
    interval: type === 'Recurring' ? interval : null,
    validityDays: type === 'OneTime' ? Number(validity) : null,
    locationAccess: allLocations ? 'AllLocations' : 'SelectedLocations',
    locationIds: allLocations ? [] : locationIds,
    minimumCommitmentMonths: type === 'Recurring' ? Number(commitment) : 0,
    maxFreezeDaysPerYear: type === 'Recurring' ? Number(freeze) : 0,
    joiningFee: { amount: toMinor(joiningFee), currency },
    entitlements: rows.map((r) => ({
      serviceId: r.serviceId,
      allowanceType: r.allowanceType,
      quantity: r.allowanceType === 'Unlimited' ? null : Number(r.quantity),
      period: r.allowanceType === 'PerPeriod' ? r.period : null,
    })),
  });

  const save = useMutation({
    mutationFn: () => (plan ? updatePlan(gymId, plan.id, body(), { headers: { 'If-Match': `"${plan.version}"` } }) : createPlan(gymId, body())),
    meta: { handlesErrors: true },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: getGetPlansQueryKey(gymId) });
      toast.success(t('settings.saved'));
      onDone();
    },
    onError: (error) => {
      if (error instanceof ApiError && error.status === 412) {
        void queryClient.invalidateQueries({ queryKey: getGetPlansQueryKey(gymId) });
      }
    },
  });

  const unused = services.filter((s) => rows.every((r) => r.serviceId !== s.id));
  const update = (index: number, change: Partial<Row>) => setRows(rows.map((r, i) => (i === index ? { ...r, ...change } : r)));

  return (
    <form
      noValidate
      className="space-y-5"
      onSubmit={(event) => {
        event.preventDefault();
        setTried(true);
        if (Object.values(errors).every((e) => !e)) {
          save.mutate();
        }
      }}
    >
      <div className="grid gap-4 sm:grid-cols-2">
        <Field id="offer-name" label={t('settings.name')} error={shown('name')}>
          <Input id="offer-name" value={name} onChange={(e) => setName(e.target.value)} />
        </Field>
        <Field id="offer-price" label={t('catalog.price', { currency })} error={shown('price')}>
          <Input id="offer-price" inputMode="numeric" value={price} onChange={(e) => setPrice(e.target.value.trim())} />
        </Field>
      </div>
      <Field id="offer-description" label={t('catalog.description')} optional>
        <Input id="offer-description" value={description} onChange={(e) => setDescription(e.target.value)} />
      </Field>

      <div className="grid gap-4 sm:grid-cols-2">
        <Field id="offer-type" label={t('catalog.type')}>
          <Select id="offer-type" value={type} onChange={(e) => setType(e.target.value as BillingType)}>
            <option value="Recurring">{t('catalog.recurring')}</option>
            <option value="OneTime">{t('catalog.oneTime')}</option>
          </Select>
        </Field>
        {type === 'Recurring' ? (
          <Field id="offer-interval" label={t('catalog.renews')}>
            <Select id="offer-interval" value={interval} onChange={(e) => setInterval(e.target.value as NonNullable<BillingInterval>)}>
              <option value="Month">{t('catalog.monthly')}</option>
              <option value="Year">{t('catalog.yearly')}</option>
            </Select>
          </Field>
        ) : (
          <Field id="offer-validity" label={t('catalog.validityDays')} error={shown('validity')}>
            <Input id="offer-validity" inputMode="numeric" value={validity} onChange={(e) => setValidity(e.target.value.trim())} />
          </Field>
        )}
      </div>

      <fieldset className="space-y-3">
        <legend className="text-sm font-medium">{t('catalog.included')}</legend>
        {rows.map((row, index) => {
          const service = services.find((s) => s.id === row.serviceId);
          return (
            <div key={row.serviceId} className="flex flex-wrap items-end gap-2 rounded-lg border p-3">
              <p className="min-w-40 flex-1 pb-2 text-sm font-medium">{service?.name ?? '…'}</p>
              <Field id={`allowance-${index}`} label={t('catalog.limit')}>
                <Select id={`allowance-${index}`} value={row.allowanceType} onChange={(e) => update(index, { allowanceType: e.target.value as AllowanceType })}>
                  <option value="Unlimited">{t('catalog.unlimited')}</option>
                  <option value="PerPeriod">{t('catalog.perPeriodLabel')}</option>
                  <option value="Total">{t('catalog.totalLabel')}</option>
                </Select>
              </Field>
              {row.allowanceType !== 'Unlimited' && (
                <Field id={`quantity-${index}`} label={t('catalog.times')}>
                  <Input id={`quantity-${index}`} inputMode="numeric" className="w-20" value={row.quantity} onChange={(e) => update(index, { quantity: e.target.value.trim() })} />
                </Field>
              )}
              {row.allowanceType === 'PerPeriod' && (
                <Field id={`period-${index}`} label={t('catalog.per')}>
                  <Select id={`period-${index}`} value={row.period} onChange={(e) => update(index, { period: e.target.value as NonNullable<AllowancePeriod> })}>
                    <option value="Day">{t('catalog.periods.Day')}</option>
                    <option value="Week">{t('catalog.periods.Week')}</option>
                    <option value="Month">{t('catalog.periods.Month')}</option>
                  </Select>
                </Field>
              )}
              <Button type="button" variant="ghost" size="sm" onClick={() => setRows(rows.filter((_, i) => i !== index))}>
                <X aria-hidden />
                <span className="sr-only">
                  {t('catalog.removeService')}: {service?.name}
                </span>
              </Button>
            </div>
          );
        })}
        {unused.length > 0 && (
          <div className="flex items-end gap-2">
            <Field id="add-service" label={t('catalog.addIncluded')}>
              <Select
                id="add-service"
                value=""
                onChange={(e) => e.target.value && setRows([...rows, { serviceId: e.target.value, allowanceType: 'Unlimited', quantity: '1', period: 'Month' }])}
              >
                <option value="">—</option>
                {unused.map((s) => (
                  <option key={s.id} value={s.id}>
                    {s.name}
                  </option>
                ))}
              </Select>
            </Field>
            <Plus aria-hidden className="mb-2.5 size-4 text-muted-foreground" />
          </div>
        )}
        {services.length === 0 && <p className="text-sm text-muted-foreground">{t('catalog.addServicesFirst')}</p>}
        {tried && errors.rows && (
          <p role="alert" className="text-sm text-danger-text">
            {t(errorKey(errors.rows))}
          </p>
        )}
      </fieldset>

      <fieldset className="space-y-2">
        <legend className="text-sm font-medium">{t('catalog.validAt')}</legend>
        <label className="flex items-center gap-2 text-sm">
          <input type="radio" name="location-access" className="size-4 accent-primary" checked={allLocations} onChange={() => setAllLocations(true)} />
          {t('catalog.allLocations')}
        </label>
        <label className="flex items-center gap-2 text-sm">
          <input type="radio" name="location-access" className="size-4 accent-primary" checked={!allLocations} onChange={() => setAllLocations(false)} />
          {t('catalog.selectedLocations')}
        </label>
        {!allLocations && <LocationChoice locations={locations} selected={locationIds} onChange={setLocationIds} error={tried ? errors.locations : undefined} />}
      </fieldset>

      <div>
        <Button type="button" variant="ghost" size="sm" aria-expanded={more} onClick={() => setMore(!more)}>
          <ChevronDown aria-hidden className={more ? 'rotate-180' : ''} />
          {t('catalog.moreOptions')}
        </Button>
        {more && (
          <div className="mt-3 grid gap-4 sm:grid-cols-3">
            {type === 'Recurring' && (
              <>
                <Field id="offer-commitment" label={t('catalog.commitment')} hint={t('catalog.zeroNone')} error={shown('commitment')}>
                  <Input id="offer-commitment" inputMode="numeric" value={commitment} onChange={(e) => setCommitment(e.target.value.trim())} />
                </Field>
                <Field id="offer-freeze" label={t('catalog.freeze')} hint={t('catalog.zeroNone')} error={shown('freeze')}>
                  <Input id="offer-freeze" inputMode="numeric" value={freeze} onChange={(e) => setFreeze(e.target.value.trim())} />
                </Field>
              </>
            )}
            <Field id="offer-joining" label={t('catalog.joiningFee', { currency })} hint={t('catalog.zeroNone')} error={shown('joiningFee')}>
              <Input id="offer-joining" inputMode="numeric" value={joiningFee} onChange={(e) => setJoiningFee(e.target.value.trim())} />
            </Field>
          </div>
        )}
      </div>

      {plan && <p className="text-sm text-muted-foreground">{t('catalog.priceSnapshot')}</p>}
      {save.isError && <ErrorMessage error={save.error} />}
      <div className="flex gap-2">
        <Button type="submit" disabled={save.isPending}>
          {plan ? t('common.save') : t('catalog.addOffer')}
        </Button>
        <Button type="button" variant="ghost" onClick={onDone}>
          {t('common.cancel')}
        </Button>
      </div>
    </form>
  );
}
