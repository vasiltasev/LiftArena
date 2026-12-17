import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import { cancelAppointment, cancelAppointmentSeries, getGetMyAppointmentsQueryKey, useGetLocations, useGetMyAppointments, type AppointmentResponse } from '@liftarena/shared/api';
import { formatDateTime, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';

/** My appointments (#126): upcoming and just past, with their status; cancel (free before the gym's cutoff). */
export default function MyAppointments() {
  const { t } = useTranslation();
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? '';
  const list = useGetMyAppointments(gymId, { query: { enabled: Boolean(gym) } });
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gym) } });
  const zoneOf = (id: string) => locations.data?.find((l) => l.id === id)?.timeZone ?? 'Europe/Skopje';

  return (
    <Screen title={t('mobile.appointments.mine')} subtitle={gym?.name} back>
      {list.isError && <ErrorMessage error={list.error} onRetry={() => void list.refetch()} />}
      {list.isSuccess && list.data.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('mobile.appointments.none')}</Text>}
      {list.data?.map((a) => <Row key={a.id} gymId={gymId} appointment={a} zone={zoneOf(a.locationId)} />)}
    </Screen>
  );
}

function Row({ gymId, appointment: a, zone }: { gymId: string; appointment: AppointmentResponse; zone: string }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const queryClient = useQueryClient();
  const [openedAt] = useState(() => Date.now());
  const cancel = useMutation({
    mutationFn: () => cancelAppointment(gymId, a.id, {}),
    meta: { handlesErrors: true },
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: getGetMyAppointmentsQueryKey(gymId) }),
  });
  const cancelRest = useMutation({
    mutationFn: () => cancelAppointmentSeries(gymId, a.seriesId!),
    meta: { handlesErrors: true },
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: getGetMyAppointmentsQueryKey(gymId) }),
  });
  const active = (a.status === 'Requested' || a.status === 'Confirmed') && Date.parse(a.startsAt) > openedAt;
  const free = a.status === 'Requested' || Date.parse(a.cancelsFreeUntil) > openedAt;

  return (
    <View className="gap-2 rounded-lg border border-border bg-surface p-4">
      <View className="flex-row items-start justify-between gap-3">
        <View className="flex-1">
          <Text className="font-inter-semibold text-base text-foreground">{a.serviceName}</Text>
          <Text className="font-inter text-sm text-muted-foreground">
            {formatDateTime(a.startsAt, language, zone)} · {`${a.otherFirstName} ${a.otherLastName}`.trim()}
          </Text>
        </View>
        <Text className="font-inter-medium text-sm text-foreground">{t(`appointments.statuses.${a.status}`)}</Text>
      </View>
      {active && (
        <>
          <Text className="font-inter text-sm text-muted-foreground">
            {free ? t('mobile.appointments.cancelFree') : t('mobile.appointments.cancelLate')}
          </Text>
          <Pressable accessibilityRole="button" disabled={cancel.isPending} onPress={() => cancel.mutate()} className="self-start rounded-full border border-danger-text px-4 py-2">
            <Text className="font-inter-medium text-sm text-danger-text">{t('mobile.appointments.cancel')}</Text>
          </Pressable>
          {a.seriesId && (
            <Pressable accessibilityRole="button" disabled={cancelRest.isPending} onPress={() => cancelRest.mutate()} className="self-start rounded-full border border-danger-text px-4 py-2">
              <Text className="font-inter-medium text-sm text-danger-text">{t('mobile.series.cancelRest')}</Text>
            </Pressable>
          )}
        </>
      )}
      {cancel.isError && <ErrorMessage error={cancel.error} />}
    </View>
  );
}
