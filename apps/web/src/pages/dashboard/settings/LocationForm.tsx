import { zodResolver } from '@hookform/resolvers/zod';
import { useMemo } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { z } from 'zod';
import type { LocationResponse } from '@liftarena/shared/api';
import { requiredText } from '@liftarena/shared/validation';
import { describedBy, Field, Select } from '@/components/form';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';

/** Same limits as the API's validator; the API stays the authority. Capacity is text here (an empty field = no limit). */
const schema = z.object({
  name: requiredText(100),
  address: z.string().trim().max(200, 'common.too_long'),
  city: z.string().trim().max(100, 'common.too_long'),
  timeZone: z.string().min(1, 'tenancy.time_zone_invalid'),
  maxCapacity: z.string().regex(/^(|[1-9]\d{0,4}|100000)$/, 'tenancy.capacity_invalid'),
});

export type LocationFormValues = z.infer<typeof schema>;

/** IANA zones the browser knows, North Macedonia's first (most gyms), then the rest alphabetically. */
function timeZones(): string[] {
  const all = typeof Intl.supportedValuesOf === 'function' ? Intl.supportedValuesOf('timeZone') : [];
  return ['Europe/Skopje', ...all.filter((zone) => zone !== 'Europe/Skopje')];
}

export function toFormValues(location?: LocationResponse): LocationFormValues {
  return {
    name: location?.name ?? '',
    address: location?.address ?? '',
    city: location?.city ?? '',
    timeZone: location?.timeZone ?? 'Europe/Skopje',
    maxCapacity: location?.maxCapacity ? String(location.maxCapacity) : '',
  };
}

export function LocationForm({
  initial,
  submitLabel,
  pending,
  onSubmit,
  onCancel,
}: {
  initial: LocationFormValues;
  submitLabel: string;
  pending: boolean;
  onSubmit: (values: LocationFormValues) => void;
  onCancel: () => void;
}) {
  const { t } = useTranslation();
  const zones = useMemo(() => timeZones(), []);
  const {
    register,
    handleSubmit,
    formState: { errors },
  } = useForm<LocationFormValues>({ resolver: zodResolver(schema), defaultValues: initial });

  return (
    <form onSubmit={handleSubmit(onSubmit)} noValidate className="space-y-4">
      <Field id="location-name" label={t('settings.name')} error={errors.name}>
        <Input id="location-name" {...describedBy('location-name', errors.name)} {...register('name')} />
      </Field>
      <div className="grid gap-4 sm:grid-cols-2">
        <Field id="location-address" label={t('settings.address')} error={errors.address} optional>
          <Input id="location-address" autoComplete="street-address" {...register('address')} />
        </Field>
        <Field id="location-city" label={t('settings.city')} error={errors.city} optional>
          <Input id="location-city" autoComplete="address-level2" {...register('city')} />
        </Field>
      </div>
      <div className="grid gap-4 sm:grid-cols-2">
        <Field id="location-zone" label={t('settings.timeZone')} error={errors.timeZone}>
          <Select id="location-zone" {...register('timeZone')}>
            {zones.map((zone) => (
              <option key={zone} value={zone}>
                {zone}
              </option>
            ))}
          </Select>
        </Field>
        <Field id="location-capacity" label={t('settings.maxCapacity')} hint={t('settings.maxCapacityHint')} error={errors.maxCapacity} optional>
          <Input id="location-capacity" inputMode="numeric" {...describedBy('location-capacity', errors.maxCapacity, true)} {...register('maxCapacity')} />
        </Field>
      </div>
      <div className="flex gap-2">
        <Button type="submit" disabled={pending}>
          {submitLabel}
        </Button>
        <Button type="button" variant="ghost" onClick={onCancel}>
          {t('common.cancel')}
        </Button>
      </div>
    </form>
  );
}
