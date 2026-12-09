import { zodResolver } from '@hookform/resolvers/zod';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useMemo } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import { getGetGymQueryKey, getGetMyGymsQueryKey, updateGym, useGetGym, type GymResponse } from '@liftarena/shared/api';
import { gymDetailsSchema, type GymDetailsValues } from '@liftarena/shared/validation';
import { ErrorMessage } from '@/components/ErrorMessage';
import { applyFieldErrors, describedBy, Field, Select } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { useGymAccess } from '@/gym/useGymAccess';
import { timeZones } from '@/lib/timeZones';

const fields = ['name', 'tagline', 'defaultTimeZone', 'defaultLanguage'] as const;

/** Settings → General: name, tagline, time zone, language. The address is shown but can't change (#22). */
export default function GeneralPage() {
  const { t } = useTranslation();
  return (
    <div className="mx-auto max-w-4xl space-y-6">
      <div className="space-y-1">
        <h1 className="font-heading text-2xl font-bold">{t('settings.general')}</h1>
        <p className="text-muted-foreground">{t('settings.generalHint')}</p>
      </div>
      <GymDetails />
    </div>
  );
}

/** Also wizard step 1 when the owner comes back to it. `onSaved` lets the wizard move on. */
export function GymDetails({ onSaved, submitLabel }: { onSaved?: () => void; submitLabel?: string }) {
  const { t } = useTranslation();
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const gym = useGetGym(gymId, { query: { enabled: Boolean(gymId) } });

  if (!access.isPending && !access.gym) {
    return <p className="text-muted-foreground">{t('settings.noGym')}</p>;
  }
  if (gym.isError) {
    return <ErrorMessage error={gym.error} onRetry={() => void gym.refetch()} />;
  }
  if (!gym.data) {
    return <Skeleton className="h-72 w-full" />;
  }
  return (
    <GymDetailsForm
      key={gym.data.id}
      gym={gym.data}
      canEdit={access.can('Gym.Edit')}
      onSaved={onSaved}
      submitLabel={submitLabel ?? t('common.save')}
    />
  );
}

function GymDetailsForm({ gym, canEdit, onSaved, submitLabel }: { gym: GymResponse; canEdit: boolean; onSaved?: () => void; submitLabel: string }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const zones = useMemo(() => timeZones(), []);
  const {
    register,
    handleSubmit,
    setError,
    reset,
    formState: { errors, isDirty },
  } = useForm<GymDetailsValues>({
    resolver: zodResolver(gymDetailsSchema),
    defaultValues: { name: gym.name, tagline: gym.tagline ?? '', defaultTimeZone: gym.defaultTimeZone, defaultLanguage: gym.defaultLanguage as 'mk' | 'en' },
  });

  const save = useMutation({
    // PATCH: an empty tagline is sent as "" so it is removed (null would mean "unchanged").
    mutationFn: (values: GymDetailsValues) => updateGym(gym.id, values),
    meta: { handlesErrors: true },
    onSuccess: (updated) => {
      queryClient.setQueryData(getGetGymQueryKey(gym.id), updated);
      void queryClient.invalidateQueries({ queryKey: getGetMyGymsQueryKey() }); // the name shows in the gym switcher
      reset({ name: updated.name, tagline: updated.tagline ?? '', defaultTimeZone: updated.defaultTimeZone, defaultLanguage: updated.defaultLanguage as 'mk' | 'en' });
      toast.success(t('settings.saved'));
      onSaved?.();
    },
    onError: (error) => applyFieldErrors(error, setError, fields),
  });

  return (
    <Card>
      <CardContent className="pt-6">
        <form onSubmit={handleSubmit((values) => save.mutate(values))} noValidate className="space-y-4">
          <Field id="gym-name" label={t('setup.name')} error={errors.name}>
            <Input id="gym-name" disabled={!canEdit} {...describedBy('gym-name', errors.name)} {...register('name')} />
          </Field>
          <Field id="gym-tagline" label={t('settings.tagline')} hint={t('settings.taglineHint')} error={errors.tagline} optional>
            <Input id="gym-tagline" disabled={!canEdit} {...describedBy('gym-tagline', errors.tagline, true)} {...register('tagline')} />
          </Field>
          <Field id="gym-address" label={t('settings.pageAddress')} hint={t('settings.slugFixed')}>
            <Input id="gym-address" readOnly value={`/g/${gym.slug}`} aria-describedby="gym-address-hint" className="font-mono text-muted-foreground" />
          </Field>
          <div className="flex flex-wrap gap-2">
            <Button asChild type="button" variant="outline" size="sm">
              <a href={`/g/${gym.slug}`} target="_blank" rel="noreferrer">
                {t('settings.viewPublicPage')}
              </a>
            </Button>
            <Button asChild type="button" variant="outline" size="sm">
              <a href="/print/poster" target="_blank" rel="noreferrer">
                {t('settings.printPoster')}
              </a>
            </Button>
          </div>
          <div className="grid gap-4 sm:grid-cols-2">
            <Field id="gym-zone" label={t('setup.timeZone')} error={errors.defaultTimeZone}>
              <Select id="gym-zone" disabled={!canEdit} {...register('defaultTimeZone')}>
                {zones.map((zone) => (
                  <option key={zone} value={zone}>
                    {zone}
                  </option>
                ))}
              </Select>
            </Field>
            <Field id="gym-language" label={t('setup.language')} hint={t('setup.languageHint')} error={errors.defaultLanguage}>
              <Select id="gym-language" disabled={!canEdit} {...register('defaultLanguage')}>
                <option value="mk">{t('language.mk')}</option>
                <option value="en">{t('language.en')}</option>
              </Select>
            </Field>
          </div>
          {save.isError && !Object.keys(errors).length && <ErrorMessage error={save.error} />}
          {canEdit ? (
            // In the wizard, saving without changes still moves on (nothing to send, so no request).
            <Button type={isDirty || !onSaved ? 'submit' : 'button'} disabled={save.isPending || (!isDirty && !onSaved)} onClick={!isDirty && onSaved ? onSaved : undefined}>
              {submitLabel}
            </Button>
          ) : (
            <p className="text-sm text-muted-foreground">{t('settings.notAllowed')}</p>
          )}
        </form>
      </CardContent>
    </Card>
  );
}
