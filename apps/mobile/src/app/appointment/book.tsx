import { useMutation, useQueryClient } from '@tanstack/react-query';
import { router, useLocalSearchParams } from 'expo-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, TextInput, View } from 'react-native';
import {
  bookAppointment,
  type SeriesResponse,
  getGetMyAppointmentsQueryKey,
  useGetAppointmentServices,
  useGetLocations,
  useGetProviderSlots,
  useGetServiceProviders,
} from '@liftarena/shared/api';
import { formatDateTime, formatTime, type Language } from '@liftarena/shared/format';
import { SeriesPicker } from '@/appointments/SeriesPicker';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { addDays, zonedDate } from '@/schedule/days';

const DAYS = 7;

/**
 * Book an appointment (#126, flow 6): who (the service's bookable providers), which day, which free slot (calculated by
 * the API), an optional note, then book. Services the provider approves first become a request. One Idempotency-Key
 * per screen, so a double tap books once.
 */
export default function BookAppointment() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { serviceId } = useLocalSearchParams<{ serviceId: string }>();
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? '';
  const queryClient = useQueryClient();
  const service = useGetAppointmentServices(gymId, { query: { enabled: Boolean(gym) } }).data?.find((s) => s.serviceId === serviceId);
  const providers = useGetServiceProviders(gymId, serviceId, { query: { enabled: Boolean(gym) } });
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gym) } });
  const zoneOf = (id?: string) => locations.data?.find((l) => l.id === id)?.timeZone ?? 'Europe/Skopje';
  const today = zonedDate(new Date(), zoneOf(locations.data?.find((l) => l.isActive)?.id));
  const [chosen, setChosen] = useState('');
  const provider = chosen || (providers.data?.length === 1 ? (providers.data[0]?.gymUserId ?? '') : '');
  const [day, setDay] = useState(today);
  const slots = useGetProviderSlots(gymId, provider, { serviceId, from: day, to: day }, { query: { enabled: Boolean(provider) } });
  const [slot, setSlot] = useState<string | null>(null);
  const [notes, setNotes] = useState('');
  const [key] = useState(() => `${serviceId}-${Date.now()}-${Math.random().toString(36).slice(2)}`);
  const [series, setSeries] = useState<SeriesResponse | null>(null);
  const [weekly, setWeekly] = useState(false);
  const book = useMutation({
    mutationFn: () => bookAppointment(gymId, { serviceId, providerGymUserId: provider, startsAt: slot!, notes: notes.trim() || null }, { headers: { 'Idempotency-Key': key } }),
    meta: { handlesErrors: true },
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: getGetMyAppointmentsQueryKey(gymId) }),
  });
  const picked = slots.data?.find((s) => s.startsAt === slot);
  const weekday = (date: string) => new Intl.DateTimeFormat(language === 'mk' ? 'mk-MK' : 'en-GB', { weekday: 'short', timeZone: 'UTC' }).format(new Date(`${date}T00:00:00Z`));

  if (series) {
    return (
      <Screen title={service?.name ?? t('mobile.appointments.title')} back>
        <View className="gap-2 rounded-lg bg-success-subtle p-4">
          <Text className="font-inter-semibold text-base text-success-text">
            {t(service?.requiresApproval ? 'mobile.series.requested' : 'mobile.series.booked', { count: series.appointments.length })}
          </Text>
          {series.skipped.length > 0 && (
            <Text className="font-inter text-sm text-success-text">{t('mobile.series.skipped', { count: series.skipped.length })}</Text>
          )}
        </View>
      </Screen>
    );
  }

  if (book.data) {
    return (
      <Screen title={service?.name ?? t('mobile.appointments.title')} back>
        <View className="gap-2 rounded-lg bg-success-subtle p-4">
          <Text className="font-inter-semibold text-base text-success-text">
            {t(book.data.status === 'Requested' ? 'mobile.appointments.requested' : 'mobile.appointments.confirmed')}
          </Text>
          <Text className="font-inter text-sm text-success-text">{formatDateTime(book.data.startsAt, language, zoneOf(book.data.locationId))}</Text>
        </View>
        <Button onPress={() => router.replace('/appointments')}>{t('mobile.appointments.mine')}</Button>
      </Screen>
    );
  }

  return (
    <Screen title={service?.name ?? ' '} subtitle={service?.requiresApproval ? t('mobile.appointments.needsApproval') : undefined} back>
      {providers.isError && <ErrorMessage error={providers.error} onRetry={() => void providers.refetch()} />}
      {(providers.data?.length ?? 0) > 1 && (
        <View className="gap-2">
          <Text className="font-inter-medium text-sm text-muted-foreground">{t('mobile.appointments.with')}</Text>
          <View className="flex-row flex-wrap gap-2">
            {providers.data!.map((p) => (
              <Pressable
                key={p.gymUserId}
                accessibilityRole="button"
                accessibilityState={{ selected: provider === p.gymUserId }}
                onPress={() => {
                  setChosen(p.gymUserId);
                  setSlot(null);
                }}
                className={`rounded-full border px-3 py-1.5 ${provider === p.gymUserId ? 'border-inverse bg-inverse' : 'border-strong'}`}
              >
                <Text className={`font-inter text-sm ${provider === p.gymUserId ? 'text-on-inverse' : 'text-foreground'}`}>{`${p.firstName} ${p.lastName}`.trim()}</Text>
              </Pressable>
            ))}
          </View>
        </View>
      )}
      {provider !== '' && (
        <>
          <View accessibilityRole="tablist" className="flex-row justify-between">
            {Array.from({ length: DAYS }, (_, i) => addDays(today, i)).map((d) => (
              <Pressable
                key={d}
                accessibilityRole="tab"
                accessibilityState={{ selected: d === day }}
                accessibilityLabel={`${weekday(d)} ${Number(d.slice(8))}`}
                onPress={() => {
                  setDay(d);
                  setSlot(null);
                }}
                className={`w-11 items-center rounded-xl py-2 ${d === day ? 'bg-primary' : ''}`}
              >
                <Text className={`font-inter text-xs ${d === day ? 'text-primary-foreground' : 'text-muted-foreground'}`}>{weekday(d)}</Text>
                <Text className={`font-inter-semibold text-base ${d === day ? 'text-primary-foreground' : 'text-foreground'}`}>{Number(d.slice(8))}</Text>
              </Pressable>
            ))}
          </View>
          {slots.isError && <ErrorMessage error={slots.error} onRetry={() => void slots.refetch()} />}
          {slots.isSuccess && slots.data.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('mobile.appointments.noSlots')}</Text>}
          <View className="flex-row flex-wrap gap-2">
            {slots.data?.map((s) => (
              <Pressable
                key={s.startsAt}
                accessibilityRole="button"
                accessibilityState={{ selected: slot === s.startsAt }}
                onPress={() => setSlot(s.startsAt)}
                className={`w-20 items-center rounded-lg border py-2 ${slot === s.startsAt ? 'border-inverse bg-inverse' : 'border-strong'}`}
              >
                <Text className={`font-inter-medium text-sm ${slot === s.startsAt ? 'text-on-inverse' : 'text-foreground'}`}>{formatTime(s.startsAt, language, zoneOf(s.locationId))}</Text>
              </Pressable>
            ))}
          </View>
        </>
      )}
      {picked && (
        <View className="gap-3">
          <View className="gap-1.5">
            <Text className="font-inter-medium text-sm text-foreground">{t('mobile.appointments.notes')}</Text>
            <TextInput
              accessibilityLabel={t('mobile.appointments.notes')}
              value={notes}
              onChangeText={setNotes}
              maxLength={500}
              multiline
              className="min-h-12 rounded-md border border-strong bg-surface px-3 py-2 font-inter text-base text-foreground"
            />
          </View>
          {weekly ? (
            <SeriesPicker
              gymId={gymId}
              serviceId={serviceId}
              provider={provider}
              startsAt={picked.startsAt}
              zone={zoneOf(picked.locationId)}
              needsApproval={Boolean(service?.requiresApproval)}
              notes={notes}
              onDone={setSeries}
            />
          ) : (
            <>
          <Button loading={book.isPending} onPress={() => book.mutate()}>
            {t(service?.requiresApproval ? 'mobile.appointments.request' : 'mobile.appointments.book', { time: formatTime(picked.startsAt, language, zoneOf(picked.locationId)) })}
          </Button>
              <Button variant="outline" onPress={() => setWeekly(true)}>
                {t('mobile.series.repeat')}
              </Button>
            </>
          )}
        </View>
      )}
      {book.isError && <ErrorMessage error={book.error} />}
    </Screen>
  );
}
