import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useLocalSearchParams } from 'expo-router';
import { Clock, MapPin, Tag, Users } from 'lucide-react-native';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Image, Text, View } from 'react-native';
import {
  bookClass,
  cancelBooking,
  claimWaitlistSpot,
  getGetMyWaitlistQueryKey,
  joinWaitlist,
  leaveWaitlist,
  getGetClassSessionQueryKey,
  getGetMyBookingsQueryKey,
  useGetClassSession,
  useGetClassTypes,
  useGetLocations,
  useGetMyBookings,
  useGetMyWaitlist,
  useGetStaffProfile,
} from '@liftarena/shared/api';
import { formatDateTime, formatTime, type Language } from '@liftarena/shared/format';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Notice, Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { reachableStorageUrl } from '@/lib/env';
import { useWatch } from '@/live/live';
import { useTheme } from '@/theme/ThemeProvider';

/**
 * Class detail (#123, flow 5, mockups p2): what, when, where, who teaches, spots, and the one action that fits: book, or
 * cancel with the free-cancellation deadline in plain words. The server decides everything (window, plan, spot); the
 * screen shows its answer. One Idempotency-Key per screen, so a double tap books once.
 */
export default function ClassDetail() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { palette } = useTheme();
  const queryClient = useQueryClient();
  const { id } = useLocalSearchParams<{ id: string }>();
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? '';
  const session = useGetClassSession(gymId, id, { query: { enabled: Boolean(gym) } });
  useWatch('Session', gymId, id); // free spots refresh live (#170)
  const types = useGetClassTypes(gymId, { includeArchived: true }, { query: { enabled: Boolean(gym) } });
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gym) } });
  const mine = useGetMyBookings(gymId, { query: { enabled: Boolean(gym) } });
  const s = session.data;
  const trainer = useGetStaffProfile(gymId, s?.trainerGymUserId ?? '', { query: { enabled: Boolean(s) } });
  const kind = types.data?.find((c) => c.id === s?.classTypeId);
  const location = locations.data?.find((l) => l.id === s?.locationId);
  const zone = location?.timeZone ?? 'Europe/Skopje';
  const booking = mine.data?.find((b) => b.classSessionId === id && b.status === 'Booked');
  const waitlist = useGetMyWaitlist(gymId, { query: { enabled: Boolean(gym) } });
  const place = waitlist.data?.find((e) => e.classSessionId === id);
  // One key per opened screen (a double tap books once); the time is read once too (render must be pure).
  const [key] = useState(() => `${id}-${Date.now()}-${Math.random().toString(36).slice(2)}`);
  const [openedAt] = useState(() => Date.now());
  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey: getGetMyBookingsQueryKey(gymId) });
    void queryClient.invalidateQueries({ queryKey: getGetClassSessionQueryKey(gymId, id) });
    void queryClient.invalidateQueries({ queryKey: getGetMyWaitlistQueryKey(gymId) });
  };
  const join = useMutation({ mutationFn: () => joinWaitlist(gymId, id), meta: { handlesErrors: true }, onSuccess: refresh });
  const leave = useMutation({ mutationFn: () => leaveWaitlist(gymId, place!.id), meta: { handlesErrors: true }, onSuccess: refresh });
  const claim = useMutation({ mutationFn: () => claimWaitlistSpot(gymId, place!.id), meta: { handlesErrors: true }, onSuccess: refresh });
  const book = useMutation({
    mutationFn: () => bookClass(gymId, id, { headers: { 'Idempotency-Key': key } }),
    meta: { handlesErrors: true },
    onSuccess: refresh,
  });
  const cancel = useMutation({
    mutationFn: () => cancelBooking(gymId, booking!.id),
    meta: { handlesErrors: true },
    onSuccess: refresh,
  });
  const left = s ? s.capacity - s.bookedCount : 0;
  const icon = palette['--color-text-secondary'];

  return (
    <Screen title={kind?.name ?? ' '} back>
      {session.isError && <ErrorMessage error={session.error} onRetry={() => void session.refetch()} />}
      {s && (
        <>
          {kind?.imageUrl && <Image source={{ uri: reachableStorageUrl(kind.imageUrl) }} className="h-40 w-full rounded-lg" accessibilityIgnoresInvertColors />}
          {s.status === 'Cancelled' && (
            <View className="rounded-lg bg-danger-subtle p-3">
              <Text className="font-inter-semibold text-base text-danger-text">{t('mobile.schedule.cancelledByGym')}</Text>
              {s.cancellationReason && (
                <Text className="font-inter text-sm text-danger-text">
                  {s.cancellationReason === 'MinimumNotReached' ? t('schedule.minimumNotReached') : s.cancellationReason}
                </Text>
              )}
            </View>
          )}
          <View className="gap-2">
            <View className="flex-row items-center gap-2">
              <Clock size={18} color={icon} />
              <Text className="font-inter text-base text-foreground">
                {formatDateTime(s.startsAt, language, zone)}–{formatTime(s.endsAt, language, zone)}
              </Text>
            </View>
            {location && (
              <View className="flex-row items-center gap-2">
                <MapPin size={18} color={icon} />
                <Text className="font-inter text-base text-foreground">{location.name}</Text>
              </View>
            )}
            <View className="flex-row items-center gap-2">
              <Users size={18} color={icon} />
              <Text className="font-inter text-base text-foreground">
                {left > 0 ? t('mobile.schedule.spotsLeft', { count: left, capacity: s.capacity }) : t('mobile.schedule.full')}
              </Text>
            </View>
            {kind?.serviceName && (
              <View className="flex-row items-center gap-2">
                <Tag size={18} color={icon} />
                <Text className="font-inter text-base text-foreground">{t('mobile.schedule.uses', { service: kind.serviceName })}</Text>
              </View>
            )}
          </View>
          {s.minParticipants != null && s.bookedCount < s.minParticipants && s.status === 'Scheduled' && (
            <Notice tone="info" icon={<Users size={18} color={palette['--color-status-info-text']} />} text={t('mobile.schedule.needsMoreLong', { count: s.minParticipants - s.bookedCount })} />
          )}
          {trainer.data && (
            <View className="flex-row items-center gap-3 rounded-lg border border-border bg-surface p-3">
              {trainer.data.photoUrl ? (
                <Image source={{ uri: reachableStorageUrl(trainer.data.photoUrl) }} className="h-12 w-12 rounded-full" accessibilityIgnoresInvertColors />
              ) : (
                <View className="h-12 w-12 items-center justify-center rounded-full bg-muted">
                  <Text className="font-inter-semibold text-base text-foreground">{trainer.data.firstName[0] ?? ''}</Text>
                </View>
              )}
              <View className="flex-1">
                <Text className="font-inter-semibold text-base text-foreground">{`${trainer.data.firstName} ${trainer.data.lastName}`}</Text>
                {trainer.data.specialties.length > 0 && <Text className="font-inter text-sm text-muted-foreground">{trainer.data.specialties.join(' · ')}</Text>}
              </View>
            </View>
          )}
          {kind?.description && <Text className="font-inter text-base text-foreground">{kind.description}</Text>}
          {booking ? (
            <View className="gap-2">
              <Notice icon={<Clock size={18} color={palette['--color-status-success-text']} />} text={t('mobile.schedule.youAreBooked')} />
              <Text className="font-inter text-sm text-muted-foreground">
                {Date.parse(booking.cancelsFreeUntil) > openedAt
                  ? t('mobile.schedule.freeUntil', { time: formatDateTime(booking.cancelsFreeUntil, language, zone) })
                  : t('mobile.schedule.lateNow')}
              </Text>
              {cancel.isError && <ErrorMessage error={cancel.error} />}
              <Button variant="destructive" loading={cancel.isPending} onPress={() => cancel.mutate()}>
                {t('mobile.schedule.cancelBooking')}
              </Button>
            </View>
          ) : (
            s.status === 'Scheduled' &&
            (place ? (
              <View className="gap-2">
                <Notice tone="info" icon={<Users size={18} color={palette['--color-status-info-text']} />} text={t('mobile.schedule.waitingPosition', { position: place.position })} />
                <Text className="font-inter text-sm text-muted-foreground">{t('mobile.schedule.waitlistHint')}</Text>
                {(claim.isError || leave.isError) && <ErrorMessage error={claim.error ?? leave.error} />}
                {place.canClaim && (
                  <Button loading={claim.isPending} onPress={() => claim.mutate()}>
                    {t('mobile.schedule.claim')}
                  </Button>
                )}
                <Button variant="outline" loading={leave.isPending} onPress={() => leave.mutate()}>
                  {t('mobile.schedule.leaveWaitlist')}
                </Button>
              </View>
            ) : left > 0 ? (
              <View className="gap-2">
                {book.isError && <ErrorMessage error={book.error} />}
                <Button loading={book.isPending} onPress={() => book.mutate()}>
                  {t('mobile.schedule.book')}
                </Button>
              </View>
            ) : (
              <View className="gap-2">
                <Text className="font-inter text-sm text-muted-foreground">{t('mobile.schedule.waitlistHint')}</Text>
                {join.isError && <ErrorMessage error={join.error} />}
                <Button loading={join.isPending} onPress={() => join.mutate()}>
                  {t('mobile.schedule.joinWaitlist')}
                </Button>
              </View>
            ))
          )}
        </>
      )}
    </Screen>
  );
}
