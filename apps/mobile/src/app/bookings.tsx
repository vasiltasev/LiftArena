import { router } from 'expo-router';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import { useGetLocations, useGetMyBookings, type MyBookingResponse } from '@liftarena/shared/api';
import { formatDateTime, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';

/** My bookings (#123): coming classes first, then what happened (cancelled, late cancelled, cancelled by the gym). */
export default function MyBookings() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? '';
  const bookings = useGetMyBookings(gymId, { query: { enabled: Boolean(gym) } });
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gym) } });
  const zone = (b: MyBookingResponse) => locations.data?.find((l) => l.id === b.locationId)?.timeZone ?? 'Europe/Skopje';
  const upcoming = (bookings.data ?? []).filter((b) => b.status === 'Booked' && b.sessionStatus === 'Scheduled');
  const other = (bookings.data ?? []).filter((b) => !upcoming.includes(b));

  const row = (b: MyBookingResponse) => (
    <Pressable
      key={b.id}
      accessibilityRole="button"
      onPress={() => router.push({ pathname: '/class/[id]', params: { id: b.classSessionId } })}
      className="overflow-hidden rounded-lg border border-border bg-surface py-3 pl-4 pr-3"
    >
      <View className="absolute bottom-0 left-0 top-0 w-1" style={{ backgroundColor: b.color }} />
      <Text className="font-inter text-sm text-muted-foreground">{formatDateTime(b.startsAt, language, zone(b))}</Text>
      <Text className="font-inter-semibold text-base text-foreground">{b.className}</Text>
      <Text className="font-inter text-sm text-muted-foreground">
        {b.spaceName}
        {b.status !== 'Booked' || b.sessionStatus !== 'Scheduled'
          ? ` · ${b.sessionStatus === 'Cancelled' ? t('mobile.schedule.cancelledByGym') : t(`mobile.schedule.statuses.${b.status}`)}`
          : ''}
      </Text>
    </Pressable>
  );

  return (
    <Screen title={t('mobile.schedule.myBookings')} back>
      {bookings.isError && <ErrorMessage error={bookings.error} onRetry={() => void bookings.refetch()} />}
      {bookings.isSuccess && upcoming.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('mobile.schedule.noBookings')}</Text>}
      {upcoming.map(row)}
      {other.length > 0 && <Text className="pt-2 font-inter-semibold text-xs uppercase tracking-wider text-muted-foreground">{t('mobile.schedule.history')}</Text>}
      {other.map(row)}
    </Screen>
  );
}
