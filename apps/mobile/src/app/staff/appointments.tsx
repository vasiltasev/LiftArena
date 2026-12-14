import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Text } from 'react-native';
import {
  getGetAppointmentsQueryKey,
  useGetAppointments,
  useGetLocations,
  useGetMyGymAccess,
} from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { ProviderAppointmentRow as Row } from '@/staff/ProviderAppointmentRow';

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
