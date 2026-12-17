import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import { approveAppointment, approveAppointmentSeries, declineAppointment, declineAppointmentSeries, finishAppointment, type AppointmentResponse } from '@liftarena/shared/api';
import { formatDateTime, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';

/** One appointment for its provider (#126, #128): approve / decline a request; after the start, held or missed. */
export function ProviderAppointmentRow({ gymId, appointment: a, zone, queryKey }: { gymId: string; appointment: AppointmentResponse; zone: string; queryKey: readonly unknown[] }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const queryClient = useQueryClient();
  const [openedAt] = useState(() => Date.now());
  const name = `${a.otherFirstName} ${a.otherLastName}`.trim() || t('roster.unknown');
  const act = useMutation({
    mutationFn: (action: 'approve' | 'decline' | 'held' | 'missed'): Promise<unknown> =>
      action === 'approve'
        ? a.seriesId
          ? approveAppointmentSeries(gymId, a.seriesId) // a weekly series is answered once (#188)
          : approveAppointment(gymId, a.id)
        : action === 'decline'
          ? a.seriesId
            ? declineAppointmentSeries(gymId, a.seriesId)
            : declineAppointment(gymId, a.id, {})
          : finishAppointment(gymId, a.id, { attended: action === 'held' }),
    meta: { handlesErrors: true },
    onSuccess: () => void queryClient.invalidateQueries({ queryKey }),
  });
  const started = Date.parse(a.startsAt) <= openedAt;
  const button = (action: 'approve' | 'decline' | 'held' | 'missed', label: string, selected = false) => (
    <Pressable
      key={action}
      accessibilityRole="button"
      accessibilityLabel={`${label}: ${name}`}
      accessibilityState={{ selected, disabled: act.isPending }}
      disabled={act.isPending || selected}
      onPress={() => act.mutate(action)}
      className={`rounded-full px-3 py-1.5 ${selected ? 'bg-inverse' : 'border border-strong'}`}
    >
      <Text className={`font-inter-medium text-sm ${selected ? 'text-on-inverse' : 'text-foreground'}`}>{label}</Text>
    </Pressable>
  );

  return (
    <View className="gap-2 rounded-lg border border-border bg-surface p-4">
      <Text className="font-inter-semibold text-base text-foreground">{name}</Text>
      <Text className="font-inter text-sm text-muted-foreground">
        {a.serviceName} · {formatDateTime(a.startsAt, language, zone)}
      </Text>
      {a.notes && <Text className="font-inter text-sm text-foreground">{a.notes}</Text>}
      <View className="flex-row flex-wrap gap-2">
        {a.status === 'Requested' &&
          (a.seriesId
            ? [button('approve', t('mobile.series.approveAll')), button('decline', t('mobile.series.declineAll'))]
            : [button('approve', t('appointments.approve')), button('decline', t('appointments.decline'))])}
        {a.status !== 'Requested' && started && [
          button('held', t('appointments.statuses.Completed'), a.status === 'Completed'),
          button('missed', t('appointments.statuses.NoShow'), a.status === 'NoShow'),
        ]}
        {a.status === 'Confirmed' && !started && <Text className="font-inter text-sm text-muted-foreground">{t('appointments.statuses.Confirmed')}</Text>}
      </View>
      {act.isError && <ErrorMessage error={act.error} />}
    </View>
  );
}
