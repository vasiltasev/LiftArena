import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useLocalSearchParams } from 'expo-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import {
  bookFacility,
  cancelFacilityBooking,
  getGetFacilitySlotsQueryKey,
  getGetMyFacilityBookingsQueryKey,
  useGetFacilities,
  useGetFacilitySlots,
  useGetLocations,
  useGetMyFacilityBookings,
  type FacilityBookingResponse,
} from '@liftarena/shared/api';
import { formatDateTime, formatTime, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { addDays, zonedDate } from '@/schedule/days';

const DAYS = 7;

/**
 * A facility booked in slots (#127): pick a day, see the times with places left, book one (one Idempotency-Key per
 * booking attempt), and see / cancel your own bookings. At the door, the booking is the ticket.
 */
export default function Facility() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { id } = useLocalSearchParams<{ id: string }>();
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? '';
  const queryClient = useQueryClient();
  const facility = useGetFacilities(gymId, { query: { enabled: Boolean(gym) } }).data?.find((f) => f.spaceId === id);
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gym) } });
  const zone = locations.data?.find((l) => l.id === facility?.locationId)?.timeZone ?? 'Europe/Skopje';
  const today = zonedDate(new Date(), zone);
  const [day, setDay] = useState(today);
  const slots = useGetFacilitySlots(gymId, id, { date: day }, { query: { enabled: Boolean(gym) } });
  const mine = useGetMyFacilityBookings(gymId, { query: { enabled: Boolean(gym) } });
  const myHere = (mine.data ?? []).filter((b) => b.spaceId === id && b.status === 'Booked');
  const [attempt, setAttempt] = useState(0);
  const book = useMutation({
    mutationFn: (startsAt: string) => bookFacility(gymId, id, { startsAt }, { headers: { 'Idempotency-Key': `${id}-${startsAt}-${attempt}` } }),
    meta: { handlesErrors: true },
    onSettled: () => {
      setAttempt((a) => a + 1);
      void queryClient.invalidateQueries({ queryKey: getGetFacilitySlotsQueryKey(gymId, id, { date: day }) });
      void queryClient.invalidateQueries({ queryKey: getGetMyFacilityBookingsQueryKey(gymId) });
    },
  });
  const weekday = (date: string) => new Intl.DateTimeFormat(language === 'mk' ? 'mk-MK' : 'en-GB', { weekday: 'short', timeZone: 'UTC' }).format(new Date(`${date}T00:00:00Z`));

  return (
    <Screen title={facility?.name ?? ' '} subtitle={facility ? t('mobile.facilities.bookSlot', { minutes: facility.slotMinutes }) : undefined} back>
      {myHere.length > 0 && (
        <View className="gap-2">
          <Text className="font-inter-semibold text-base text-foreground">{t('mobile.facilities.mine')}</Text>
          {myHere.map((b) => (
            <Mine key={b.id} gymId={gymId} booking={b} zone={zone} day={day} />
          ))}
        </View>
      )}
      <View accessibilityRole="tablist" className="flex-row justify-between">
        {Array.from({ length: DAYS }, (_, i) => addDays(today, i)).map((d) => (
          <Pressable
            key={d}
            accessibilityRole="tab"
            accessibilityState={{ selected: d === day }}
            accessibilityLabel={`${weekday(d)} ${Number(d.slice(8))}`}
            onPress={() => setDay(d)}
            className={`w-11 items-center rounded-xl py-2 ${d === day ? 'bg-primary' : ''}`}
          >
            <Text className={`font-inter text-xs ${d === day ? 'text-primary-foreground' : 'text-muted-foreground'}`}>{weekday(d)}</Text>
            <Text className={`font-inter-semibold text-base ${d === day ? 'text-primary-foreground' : 'text-foreground'}`}>{Number(d.slice(8))}</Text>
          </Pressable>
        ))}
      </View>
      {slots.isError && <ErrorMessage error={slots.error} onRetry={() => void slots.refetch()} />}
      {slots.isSuccess && slots.data.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('mobile.facilities.noSlots')}</Text>}
      {book.isError && <ErrorMessage error={book.error} />}
      {slots.data?.map((s) => {
        const left = s.capacity - s.booked;
        const time = `${formatTime(s.startsAt, language, zone)}–${formatTime(s.endsAt, language, zone)}`;
        return (
          <View key={s.startsAt} className="flex-row items-center gap-3 rounded-lg border border-border bg-surface px-4 py-3">
            <View className="flex-1">
              <Text className="font-inter-semibold text-base text-foreground">{time}</Text>
              <Text className="font-inter text-sm text-muted-foreground">
                {s.bookedByMe ? t('mobile.facilities.yours') : left > 0 ? t('mobile.facilities.left', { count: left }) : t('mobile.schedule.full')}
              </Text>
            </View>
            {!s.bookedByMe && left > 0 && (
              <Pressable
                accessibilityRole="button"
                accessibilityLabel={t('mobile.facilities.book', { time })}
                disabled={book.isPending}
                onPress={() => book.mutate(s.startsAt)}
                className="rounded-full bg-primary px-4 py-2"
              >
                <Text className="font-inter-medium text-sm text-primary-foreground">{t('mobile.facilities.bookShort')}</Text>
              </Pressable>
            )}
          </View>
        );
      })}
    </Screen>
  );
}

function Mine({ gymId, booking: b, zone, day }: { gymId: string; booking: FacilityBookingResponse; zone: string; day: string }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const queryClient = useQueryClient();
  const [openedAt] = useState(() => Date.now());
  const cancel = useMutation({
    mutationFn: () => cancelFacilityBooking(gymId, b.id),
    meta: { handlesErrors: true },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: getGetMyFacilityBookingsQueryKey(gymId) });
      void queryClient.invalidateQueries({ queryKey: getGetFacilitySlotsQueryKey(gymId, b.spaceId, { date: day }) });
    },
  });
  const free = Date.parse(b.cancelsFreeUntil) > openedAt;

  return (
    <View className="gap-2 rounded-lg bg-success-subtle p-3">
      <Text className="font-inter-semibold text-base text-success-text">{formatDateTime(b.startsAt, language, zone)}</Text>
      <Text className="font-inter text-sm text-success-text">{free ? t('mobile.appointments.cancelFree') : t('mobile.facilities.cancelLate')}</Text>
      <Pressable accessibilityRole="button" disabled={cancel.isPending} onPress={() => cancel.mutate()} className="self-start rounded-full border border-danger-text px-4 py-2">
        <Text className="font-inter-medium text-sm text-danger-text">{t('mobile.appointments.cancel')}</Text>
      </Pressable>
      {cancel.isError && <ErrorMessage error={cancel.error} />}
    </View>
  );
}
