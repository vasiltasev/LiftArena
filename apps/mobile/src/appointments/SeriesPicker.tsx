import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import { previewAppointmentSeries, requestAppointmentSeries, type SeriesResponse } from '@liftarena/shared/api';
import { formatDate, formatTime, type Language } from '@liftarena/shared/format';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';

/**
 * "Repeat weekly" under a chosen time (#188): how many weeks, which dates are free (taken ones are skipped), a warning
 * when the plan doesn't cover them all, then one request for the whole series. The provider approves it once.
 */
export function SeriesPicker({
  gymId, serviceId, provider, startsAt, zone, needsApproval, notes, onDone,
}: {
  gymId: string; serviceId: string; provider: string; startsAt: string; zone: string; needsApproval: boolean; notes: string; onDone: (series: SeriesResponse) => void;
}) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const client = useQueryClient();
  const [weeks, setWeeks] = useState(4);
  const [key] = useState(() => `series-${Date.now()}-${Math.random().toString(36).slice(2)}`);
  const preview = useQuery({
    queryKey: ['series-preview', gymId, serviceId, provider, startsAt, weeks],
    queryFn: () => previewAppointmentSeries(gymId, { serviceId, providerGymUserId: provider, startsAt, weeks }),
  });
  const free = (preview.data?.dates ?? []).filter((d) => d.free).map((d) => d.startsAt);
  const remaining = preview.data?.remaining;
  const request = useMutation({
    mutationFn: () => requestAppointmentSeries(gymId, { serviceId, providerGymUserId: provider, dates: free, notes: notes.trim() || null }, { headers: { 'Idempotency-Key': `${key}-${weeks}` } }),
    meta: { handlesErrors: true },
    onSuccess: (series) => {
      void client.invalidateQueries({ predicate: (q) => /appointments/.test(String(q.queryKey[0])) });
      onDone(series);
    },
  });

  return (
    <View className="gap-3 rounded-lg border border-border bg-surface p-4">
      <Text className="font-inter-semibold text-base text-foreground">{t('mobile.series.title')}</Text>
      <View className="flex-row items-center gap-3">
        <Pressable accessibilityRole="button" accessibilityLabel={t('mobile.series.fewer')} disabled={weeks <= 2} onPress={() => setWeeks((w) => w - 1)} className="h-10 w-10 items-center justify-center rounded-full border border-strong">
          <Text className="font-inter-semibold text-lg text-foreground">−</Text>
        </Pressable>
        <Text className="font-inter text-base text-foreground">{t('mobile.series.weeks', { count: weeks })}</Text>
        <Pressable accessibilityRole="button" accessibilityLabel={t('mobile.series.more')} disabled={weeks >= 12} onPress={() => setWeeks((w) => w + 1)} className="h-10 w-10 items-center justify-center rounded-full border border-strong">
          <Text className="font-inter-semibold text-lg text-foreground">+</Text>
        </Pressable>
      </View>
      {preview.isError && <ErrorMessage error={preview.error} />}
      {(preview.data?.dates ?? []).map((d) => (
        <Text key={d.startsAt} className={`font-inter text-sm ${d.free ? 'text-foreground' : 'text-muted-foreground line-through'}`}>
          {`${formatDate(new Intl.DateTimeFormat('sv-SE', { timeZone: zone }).format(new Date(d.startsAt)), language)} ${formatTime(d.startsAt, language, zone)}`}
          {d.free ? '' : ` · ${t('mobile.series.taken')}`}
        </Text>
      ))}
      {remaining != null && remaining < free.length && (
        <View className="rounded-md bg-warning-subtle p-3">
          <Text className="font-inter text-sm text-warning-text">{t('mobile.series.notCovered', { left: remaining, count: free.length })}</Text>
        </View>
      )}
      {request.isError && <ErrorMessage error={request.error} />}
      <Button loading={request.isPending} disabled={free.length === 0} onPress={() => request.mutate()}>
        {t(needsApproval ? 'mobile.series.request' : 'mobile.series.book', { count: free.length })}
      </Button>
    </View>
  );
}
