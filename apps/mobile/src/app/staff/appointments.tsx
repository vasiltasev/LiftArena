import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import {
  approveAppointment,
  declineAppointment,
  finishAppointment,
  getGetAppointmentsQueryKey,
  useGetAppointments,
  useGetLocations,
  useGetMyGymAccess,
  type AppointmentResponse,
} from '@liftarena/shared/api';
import { formatDateTime, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';

/**
 * A provider's appointments (#126; the full Requests / Today tabs come with #128): requests waiting for an answer
 * first, then the coming two weeks; after the start, mark held or missed.
 */
export default function ProviderAppointments() {
  const { t } = useTranslation();
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? '';
  const me = useGetMyGymAccess(gymId, { query: { enabled: Boolean(gym) } }).data?.gymUserId ?? '';
  const [range] = useState(() => ({ from: new Date(Date.now() - 86_400_000).toISOString(), to: new Date(Date.now() + 14 * 86_400_000).toISOString() }));
  const params = { providerGymUserId: me, ...range };
  const list = useGetAppointments(gymId, params, { query: { enabled: Boolean(me) } });
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gym) } });
  const zoneOf = (id: string) => locations.data?.find((l) => l.id === id)?.timeZone ?? 'Europe/Skopje';
  const rows = (list.data ?? []).filter((a) => a.status !== 'Declined' && a.status !== 'Expired' && a.status !== 'Cancelled');
  const requests = rows.filter((a) => a.status === 'Requested');
  const others = rows.filter((a) => a.status !== 'Requested');
  const queryKey = getGetAppointmentsQueryKey(gymId, params);

  return (
    <Screen title={t('mobile.appointments.providerTitle')} subtitle={gym?.name} back>
      {list.isError && <ErrorMessage error={list.error} onRetry={() => void list.refetch()} />}
      {requests.length > 0 && <Text className="font-inter-semibold text-base text-foreground">{t('mobile.appointments.requests', { count: requests.length })}</Text>}
      {requests.map((a) => <Row key={a.id} gymId={gymId} appointment={a} zone={zoneOf(a.locationId)} queryKey={queryKey} />)}
      {others.length > 0 && <Text className="font-inter-semibold text-base text-foreground">{t('mobile.appointments.coming')}</Text>}
      {others.map((a) => <Row key={a.id} gymId={gymId} appointment={a} zone={zoneOf(a.locationId)} queryKey={queryKey} />)}
      {list.isSuccess && rows.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('appointments.empty')}</Text>}
    </Screen>
  );
}

function Row({ gymId, appointment: a, zone, queryKey }: { gymId: string; appointment: AppointmentResponse; zone: string; queryKey: readonly unknown[] }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const queryClient = useQueryClient();
  const [openedAt] = useState(() => Date.now());
  const name = `${a.otherFirstName} ${a.otherLastName}`.trim() || t('roster.unknown');
  const act = useMutation({
    mutationFn: (action: 'approve' | 'decline' | 'held' | 'missed') =>
      action === 'approve'
        ? approveAppointment(gymId, a.id)
        : action === 'decline'
          ? declineAppointment(gymId, a.id, {})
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
        {a.status === 'Requested' && [button('approve', t('appointments.approve')), button('decline', t('appointments.decline'))]}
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
