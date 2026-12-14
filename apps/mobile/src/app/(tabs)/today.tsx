import { router } from 'expo-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import { getGetAppointmentsQueryKey, useGetAppointments, useGetClassSessions, useGetClassTypes, useGetLocations } from '@liftarena/shared/api';
import { formatTime, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { addDays, zonedDate } from '@/schedule/days';
import { ProviderAppointmentRow } from '@/staff/ProviderAppointmentRow';
import { useAppView } from '@/staff/view';

/**
 * Staff tab "Today" (#128, design/screens.md): the classes I teach today (tap for the roster) and today's appointments.
 * Specialists see appointments only. The Clock in / out button joins with the staff time clock (#131).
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
  const weekday = new Intl.DateTimeFormat(language === 'mk' ? 'mk-MK' : 'en-GB', { weekday: 'long', day: 'numeric', month: 'long', timeZone: zone }).format(now);

  return (
    <Screen title={t('mobile.today.title')} subtitle={`${gym?.name ?? ''} · ${weekday}`}>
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
