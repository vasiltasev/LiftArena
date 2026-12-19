import { router } from 'expo-router';
import { Clock } from 'lucide-react-native';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import { getGetAppointmentsQueryKey, useGetAppointments, useGetClassSessions, useGetClassTypes, useGetLocations, useGetMyTimeClock } from '@liftarena/shared/api';
import { formatTime, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { DemoBanner } from '@/demo/demo';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { addDays, zonedDate } from '@/schedule/days';
import { ProviderAppointmentRow } from '@/staff/ProviderAppointmentRow';
import { useAppView } from '@/staff/view';
import { MessagesButton } from '@/components/MessagesButton';
import { NotificationBell } from '@/components/NotificationBell';
import { useTheme } from '@/theme/ThemeProvider';

/**
 * Staff tab "Today" (#128, design/screens.md): the classes I teach today (tap for the roster) and today's appointments.
 * Specialists see appointments only. On top, the time clock (#131): clocked in since when, and Clock in / out, which
 * opens the Check-in tab on its Time clock segment.
 */
export default function Today() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? '';
  const { gymUserId: me, isTrainer } = useAppView();
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gym) } });
  const zone = locations.data?.find((l) => l.isActive)?.timeZone ?? 'Europe/Skopje';
  const zoneOf = (id: string) => locations.data?.find((l) => l.id === id)?.timeZone ?? zone;
  const [now] = useState(() => new Date());
  const today = zonedDate(now, zone);
  const window = { from: `${addDays(today, -1)}T12:00:00Z`, to: `${addDays(today, 1)}T12:00:00Z` }; // wide enough for any zone, filtered below
  const sessions = useGetClassSessions(gymId, { ...window, trainerGymUserId: me }, { query: { enabled: Boolean(me) && isTrainer } });
  const types = useGetClassTypes(gymId, { includeArchived: true }, { query: { enabled: Boolean(gym) && isTrainer } });
  const params = { providerGymUserId: me, ...window };
  const appointments = useGetAppointments(gymId, params, { query: { enabled: Boolean(me) } });
  const classes = (sessions.data ?? []).filter((s) => s.status !== 'Cancelled' && zonedDate(s.startsAt, zoneOf(s.locationId)) === today).sort((a, b) => a.startsAt.localeCompare(b.startsAt));
  const visits = (appointments.data ?? [])
    .filter((a) => (a.status === 'Confirmed' || a.status === 'Completed' || a.status === 'NoShow') && zonedDate(a.startsAt, zoneOf(a.locationId)) === today)
    .sort((a, b) => a.startsAt.localeCompare(b.startsAt));
  const { palette } = useTheme();
  const clock = useGetMyTimeClock(gymId, { query: { enabled: Boolean(gym), refetchInterval: 30_000 } });
  const weekday = new Intl.DateTimeFormat(language === 'mk' ? 'mk-MK' : 'en-GB', { weekday: 'long', day: 'numeric', month: 'long', timeZone: zone }).format(now);

  return (
    <Screen title={t('mobile.today.title')} subtitle={`${gym?.name ?? ''} · ${weekday}`}>
      <DemoBanner />
      <View className="flex-row justify-end gap-2">
        <MessagesButton gymId={gym?.id} />
        <NotificationBell gymId={gym?.id} />
      </View>
      <Pressable
        accessibilityRole="button"
        onPress={() => router.push({ pathname: '/check-in', params: { mode: 'clock' } })}
        className={`flex-row items-center gap-3 rounded-lg p-4 ${clock.data?.clockedIn ? 'bg-success-subtle' : 'bg-primary'}`}
      >
        <Clock size={22} color={clock.data?.clockedIn ? palette['--color-status-success-text'] : palette['--brand-on-primary']} />
        <View className="flex-1">
          <Text className={`font-inter-semibold text-base ${clock.data?.clockedIn ? 'text-success-text' : 'text-primary-foreground'}`}>
            {clock.data?.clockedIn ? t('mobile.timeClock.clockOut') : t('mobile.timeClock.clockIn')}
          </Text>
          {clock.data?.clockedIn && clock.data.clockedInSince && (
            <Text className="font-inter text-sm text-success-text">{t('mobile.timeClock.inSince', { time: formatTime(clock.data.clockedInSince, language, zone) })}</Text>
          )}
        </View>
      </Pressable>
      {(clock.data?.needsReview ?? 0) > 0 && <Text className="font-inter text-sm text-warning-text">{t('mobile.timeClock.needsReview', { count: clock.data!.needsReview })}</Text>}
      {isTrainer && (
        <View className="gap-2">
          <Text className="font-inter-semibold text-base text-foreground">{t('mobile.today.classes')}</Text>
          {sessions.isError && <ErrorMessage error={sessions.error} onRetry={() => void sessions.refetch()} />}
          {sessions.isSuccess && classes.length === 0 && <Text className="font-inter text-sm text-muted-foreground">{t('mobile.today.noClasses')}</Text>}
          {classes.map((s) => {
            const kind = types.data?.find((c) => c.id === s.classTypeId);
            return (
              <Pressable
                key={s.id}
                accessibilityRole="button"
                onPress={() => router.push({ pathname: '/staff/roster/[id]', params: { id: s.id } })}
                className="flex-row items-center gap-3 overflow-hidden rounded-lg border border-border bg-surface py-3 pl-4 pr-3"
              >
                <View className="absolute bottom-0 left-0 top-0 w-1" style={{ backgroundColor: kind?.color ?? '#64748B' }} />
                <Text className="w-12 font-inter-medium text-sm text-foreground">{formatTime(s.startsAt, language, zoneOf(s.locationId))}</Text>
                <View className="flex-1">
                  <Text className="font-inter-semibold text-base text-foreground">{kind?.name ?? '…'}</Text>
                  <Text className="font-inter text-sm text-muted-foreground">{t('mobile.roster.booked', { booked: s.bookedCount, capacity: s.capacity })}</Text>
                </View>
              </Pressable>
            );
          })}
        </View>
      )}
      <View className="gap-2">
        <Text className="font-inter-semibold text-base text-foreground">{t('mobile.today.appointments')}</Text>
        {appointments.isError && <ErrorMessage error={appointments.error} onRetry={() => void appointments.refetch()} />}
        {appointments.isSuccess && visits.length === 0 && <Text className="font-inter text-sm text-muted-foreground">{t('mobile.today.noAppointments')}</Text>}
        {visits.map((a) => (
          <ProviderAppointmentRow key={a.id} gymId={gymId} appointment={a} zone={zoneOf(a.locationId)} queryKey={getGetAppointmentsQueryKey(gymId, params)} />
        ))}
      </View>
    </Screen>
  );
}
