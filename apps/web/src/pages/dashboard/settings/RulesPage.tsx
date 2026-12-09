import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Info } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import { ApiError, getGetGymSettingsQueryKey, updateGymSettings, useGetGymSettings, type GymSettingsResponse } from '@liftarena/shared/api';
import { errorKey } from '@liftarena/shared/i18n';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Notice } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { useGymAccess } from '@/gym/useGymAccess';

/** Settings shown in Phase 1, with the same ranges as the API's validator (the API stays the authority). */
const numberFields = [
  { key: 'paymentGracePeriodDays', label: 'settings.paymentGrace', hint: 'settings.paymentGraceHint', min: 0, max: 60 },
  { key: 'autoCheckoutMinutes', label: 'settings.autoCheckout', hint: 'settings.autoCheckoutHint', min: 15, max: 1440 },
] as const;

type Draft = Record<(typeof numberFields)[number]['key'], string> & { showOccupancyToMembers: boolean };

/**
 * Settings → Rules (GymSettings, #22). Only the rules Phase 1 uses are on the page; booking and no-show rules join with
 * scheduling (Phase 2). The API takes the whole set, so the hidden values are sent back unchanged. ETag / If-Match like
 * branding: if someone saved in between, the page reloads their values instead of overwriting them.
 */
export default function RulesPage() {
  const { t } = useTranslation();
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const canManage = access.can('Settings.Manage');
  const settings = useGetGymSettings(gymId, { query: { enabled: Boolean(gymId) && canManage } });

  return (
    <div className="mx-auto max-w-4xl space-y-6">
      <div className="space-y-1">
        <h1 className="font-heading text-2xl font-bold">{t('settings.rules')}</h1>
        <p className="text-muted-foreground">{t('settings.rulesHint')}</p>
      </div>
      {!access.isPending && !access.gym && <p className="text-muted-foreground">{t('settings.noGym')}</p>}
      {access.gym && !access.isPending && !canManage && <p className="text-muted-foreground">{t('settings.notAllowed')}</p>}
      {settings.isError && <ErrorMessage error={settings.error} onRetry={() => void settings.refetch()} />}
      {settings.isPending && canManage && <Skeleton className="h-64 w-full" />}
      {settings.data && <RulesForm key={settings.data.version} gymId={gymId} saved={settings.data} />}
    </div>
  );
}

function RulesForm({ gymId, saved: { settings: saved, version } }: { gymId: string; saved: GymSettingsResponse }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [draft, setDraft] = useState<Draft>({
    paymentGracePeriodDays: String(saved.paymentGracePeriodDays),
    autoCheckoutMinutes: String(saved.autoCheckoutMinutes),
    showOccupancyToMembers: saved.showOccupancyToMembers,
  });

  const invalid = numberFields.filter(({ key, min, max }) => {
    const value = Number(draft[key]);
    return !/^\d+$/.test(draft[key]) || value < min || value > max;
  });
  const dirty =
    numberFields.some(({ key }) => draft[key] !== String(saved[key])) || draft.showOccupancyToMembers !== saved.showOccupancyToMembers;

  const save = useMutation({
    mutationFn: () =>
      updateGymSettings(
        gymId,
        {
          ...saved, // rules not on this page yet go back unchanged
          paymentGracePeriodDays: Number(draft.paymentGracePeriodDays),
          autoCheckoutMinutes: Number(draft.autoCheckoutMinutes),
          showOccupancyToMembers: draft.showOccupancyToMembers,
        },
        { headers: { 'If-Match': `"${version}"` } },
      ),
    meta: { handlesErrors: true },
    onSuccess: (updated) => {
      queryClient.setQueryData(getGetGymSettingsQueryKey(gymId), updated);
      toast.success(t('settings.saved'));
    },
    onError: (error) => {
      if (error instanceof ApiError && error.status === 412) {
        void queryClient.invalidateQueries({ queryKey: getGetGymSettingsQueryKey(gymId) });
      }
    },
  });

  return (
    <Card>
      <CardContent className="space-y-5 pt-6">
        {numberFields.map(({ key, label, hint, min, max }) => (
          <Field
            key={key}
            id={key}
            label={t(label)}
            hint={t(hint)}
            error={invalid.some((f) => f.key === key) ? { type: 'range', message: 'tenancy.setting_invalid' } : undefined}
          >
            <Input id={key} inputMode="numeric" min={min} max={max} value={draft[key]} onChange={(event) => setDraft({ ...draft, [key]: event.target.value.trim() })} className="w-32" />
          </Field>
        ))}
        <label className="flex items-center gap-3 text-sm font-medium">
          <input
            type="checkbox"
            className="size-4 accent-primary"
            checked={draft.showOccupancyToMembers}
            onChange={(event) => setDraft({ ...draft, showOccupancyToMembers: event.target.checked })}
          />
          {t('settings.showOccupancy')}
        </label>
        <Notice icon={<Info />}>
          <p>{t('settings.rulesLater')}</p>
        </Notice>
        {save.isError && save.error instanceof ApiError && save.error.status === 412 ? (
          <p role="alert" className="text-sm text-danger-text">
            {t(errorKey(save.error.code))}
          </p>
        ) : (
          save.isError && <ErrorMessage error={save.error} />
        )}
        <Button disabled={!dirty || invalid.length > 0 || save.isPending} onClick={() => save.mutate()}>
          {t('common.save')}
        </Button>
      </CardContent>
    </Card>
  );
}
