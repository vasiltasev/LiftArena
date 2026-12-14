import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import { ApiError, getGetGymSettingsQueryKey, updateGymSettings, useGetGymSettings, type GymSettingsResponse } from '@liftarena/shared/api';
import { errorKey } from '@liftarena/shared/i18n';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { useGymAccess } from '@/gym/useGymAccess';

/** Settings on the page, with the same ranges as the API's validator (the API stays the authority). */
const numberFields = [
  { section: 'general', key: 'paymentGracePeriodDays', label: 'settings.paymentGrace', hint: 'settings.paymentGraceHint', min: 0, max: 60 },
  { section: 'general', key: 'autoCheckoutMinutes', label: 'settings.autoCheckout', hint: 'settings.autoCheckoutHint', min: 15, max: 1440 },
  { section: 'classes', key: 'bookingOpensDaysBefore', label: 'settings.bookingOpens', hint: 'settings.bookingOpensHint', min: 1, max: 90 },
  { section: 'classes', key: 'bookingClosesMinutesBefore', label: 'settings.bookingCloses', hint: 'settings.bookingClosesHint', min: 0, max: 1440 },
  { section: 'classes', key: 'cancellationCutoffHours', label: 'settings.cancelCutoff', hint: 'settings.cancelCutoffHint', min: 0, max: 168 },
  { section: 'classes', key: 'waitlistPromotionCutoffHours', label: 'settings.waitlistCutoff', hint: 'settings.waitlistCutoffHint', min: 0, max: 168 },
  { section: 'classes', key: 'minGroupDecisionHours', label: 'settings.minGroupDecision', hint: 'settings.minGroupDecisionHint', min: 0, max: 168 },
  { section: 'appointments', key: 'appointmentApprovalTimeoutHours', label: 'settings.approvalTimeout', hint: 'settings.approvalTimeoutHint', min: 1, max: 168 },
  { section: 'noShows', key: 'noShowLimit', label: 'settings.noShowLimit', hint: 'settings.noShowLimitHint', min: 1, max: 100 },
  { section: 'noShows', key: 'noShowWindowDays', label: 'settings.noShowWindow', hint: 'settings.noShowWindowHint', min: 1, max: 365 },
  { section: 'noShows', key: 'noShowBlockDays', label: 'settings.noShowBlock', hint: 'settings.noShowBlockHint', min: 0, max: 365 },
] as const;

const sections = ['general', 'classes', 'appointments', 'noShows'] as const;
const flags = ['showOccupancyToMembers', 'lateCancelCountsAsNoShow'] as const;
type NumberKey = (typeof numberFields)[number]['key'];
type Draft = Record<NumberKey, string> & Record<(typeof flags)[number], boolean>;

/**
 * Settings → Rules (GymSettings, #22; class booking and no-show rules since #49). Appointment approval since #126. The
 * API takes the whole set, so values not on the page (late tolerance, unused since shifts were dropped) go back unchanged. ETag / If-Match like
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
  const [draft, setDraft] = useState<Draft>(() => ({
    ...(Object.fromEntries(numberFields.map(({ key }) => [key, String(saved[key])])) as Record<NumberKey, string>),
    showOccupancyToMembers: saved.showOccupancyToMembers,
    lateCancelCountsAsNoShow: saved.lateCancelCountsAsNoShow,
  }));

  const invalid = numberFields.filter(({ key, min, max }) => {
    const value = Number(draft[key]);
    return !/^\d+$/.test(draft[key]) || value < min || value > max;
  });
  const dirty = numberFields.some(({ key }) => draft[key] !== String(saved[key])) || flags.some((flag) => draft[flag] !== saved[flag]);

  const save = useMutation({
    mutationFn: () =>
      updateGymSettings(
        gymId,
        {
          ...saved, // rules not on this page yet go back unchanged
          ...Object.fromEntries(numberFields.map(({ key }) => [key, Number(draft[key])])),
          showOccupancyToMembers: draft.showOccupancyToMembers,
          lateCancelCountsAsNoShow: draft.lateCancelCountsAsNoShow,
        },
        { headers: { 'If-Match': `"${version}"` } },
      ),
    meta: { handlesErrors: true },
    onSuccess: (updated) => {
      queryClient.setQueryData(getGetGymSettingsQueryKey(gymId), updated);
      toast.success(t('common.saved'));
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
        {sections.map((section) => (
          <fieldset key={section} className="space-y-5 border-b pb-6 last-of-type:border-b-0">
            <legend className="mb-4 text-base font-semibold">{t(`settings.rulesSections.${section}`)}</legend>
            {numberFields
              .filter((f) => f.section === section)
              .map(({ key, label, hint, min, max }) => (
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
            {section === 'general' && <Flag checked={draft.showOccupancyToMembers} onChange={(v) => setDraft({ ...draft, showOccupancyToMembers: v })} label={t('settings.showOccupancy')} />}
            {section === 'noShows' && <Flag checked={draft.lateCancelCountsAsNoShow} onChange={(v) => setDraft({ ...draft, lateCancelCountsAsNoShow: v })} label={t('settings.lateCancelCounts')} />}
          </fieldset>
        ))}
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

function Flag({ checked, onChange, label }: { checked: boolean; onChange: (value: boolean) => void; label: string }) {
  return (
    <label className="flex items-center gap-3 text-sm font-medium">
      <input type="checkbox" className="size-4 accent-primary" checked={checked} onChange={(event) => onChange(event.target.checked)} />
      {label}
    </label>
  );
}
