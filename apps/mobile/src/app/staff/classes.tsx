import { router } from 'expo-router';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import { useGetClassSessions, useGetClassTypes, useGetLocations, useGetMyGymAccess } from '@liftarena/shared/api';
import { formatDateTime, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { window, zonedDate } from '@/schedule/days';

/**
 * A trainer's classes (#125): today and the next days, from yesterday so a class that just ended can still be marked.
 * Tapping one opens its roster. The full trainer "Today" tab comes with #128.
 */
export default function MyClasses() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? '';
  const access = useGetMyGymAccess(gymId, { query: { enabled: Boolean(gym) } });
  const me = access.data?.gymUserId ?? '';
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gym) } });
  const zone = locations.data?.find((l) => l.isActive)?.timeZone ?? 'Europe/Skopje';
  const today = zonedDate(new Date(), zone);
  const yesterday = window(today, 7);
  const sessions = useGetClassSessions(gymId, { ...yesterday, trainerGymUserId: me }, { query: { enabled: Boolean(me) } });
  const types = useGetClassTypes(gymId, { includeArchived: true }, { query: { enabled: Boolean(gym) } });
  const list = (sessions.data ?? []).filter((s) => s.status !== 'Cancelled').sort((a, b) => a.startsAt.localeCompare(b.startsAt));

  return (
    <Screen title={t('mobile.roster.myClasses')} subtitle={gym?.name} back>
      {sessions.isError && <ErrorMessage error={sessions.error} onRetry={() => void sessions.refetch()} />}
      {sessions.isSuccess && list.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('mobile.roster.noClasses')}</Text>}
      {list.map((s) => {
        const kind = types.data?.find((c) => c.id === s.classTypeId);
        return (
          <Pressable
            key={s.id}
            accessibilityRole="button"
            onPress={() => router.push({ pathname: '/staff/roster/[id]', params: { id: s.id } })}
            className="overflow-hidden rounded-lg border border-border bg-surface py-3 pl-4 pr-3"
          >
            <View className="absolute bottom-0 left-0 top-0 w-1" style={{ backgroundColor: kind?.color ?? '#64748B' }} />
            <Text className="font-inter text-sm text-muted-foreground">{formatDateTime(s.startsAt, language, zone)}</Text>
            <Text className="font-inter-semibold text-base text-foreground">{kind?.name ?? '…'}</Text>
            <Text className="font-inter text-sm text-muted-foreground">{t('mobile.roster.booked', { booked: s.bookedCount, capacity: s.capacity })}</Text>
          </Pressable>
        );
      })}
    </Screen>
  );
}
