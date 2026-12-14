import { useTranslation } from 'react-i18next';
import { Text } from 'react-native';
import { getGetAppointmentsQueryKey, useGetAppointments, useGetLocations } from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { ProviderAppointmentRow } from '@/staff/ProviderAppointmentRow';
import { useAppView, useRequestWindow } from '@/staff/view';

/** Staff tab "Requests" (#128): appointment requests waiting for my answer, soonest first. */
export default function Requests() {
  const { t } = useTranslation();
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? '';
  const { gymUserId: me } = useAppView();
  const params = { providerGymUserId: me, ...useRequestWindow() };
  const list = useGetAppointments(gymId, params, { query: { enabled: Boolean(me) } });
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gym) } });
  const zoneOf = (id: string) => locations.data?.find((l) => l.id === id)?.timeZone ?? 'Europe/Skopje';
  const requests = (list.data ?? []).filter((a) => a.status === 'Requested').sort((a, b) => a.startsAt.localeCompare(b.startsAt));

  return (
    <Screen title={t('mobile.tabs.requests')} subtitle={gym?.name}>
      {list.isError && <ErrorMessage error={list.error} onRetry={() => void list.refetch()} />}
      {list.isSuccess && requests.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('mobile.requests.none')}</Text>}
      {requests.map((a) => (
        <ProviderAppointmentRow key={a.id} gymId={gymId} appointment={a} zone={zoneOf(a.locationId)} queryKey={getGetAppointmentsQueryKey(gymId, params)} />
      ))}
    </Screen>
  );
}
