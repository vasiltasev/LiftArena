import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useLocalSearchParams } from 'expo-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import {
  getGetClassRosterQueryKey,
  getGetClassSessionQueryKey,
  markAttendance,
  runClassAnyway,
  useGetClassRoster,
  useGetClassSession,
  useGetClassTypes,
  type ClassSessionResponse,
  type RosterEntry,
} from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';

/**
 * Class roster for the trainer (#125, design/screens.md "Class roster"): who booked and who came. People who checked in
 * at the gym shortly before the class are marked already; the trainer marks the rest; after the class the job turns
 * unmarked bookings into no-shows.
 */
export default function Roster() {
  const { t } = useTranslation();
  const { id } = useLocalSearchParams<{ id: string }>();
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? '';
  const session = useGetClassSession(gymId, id, { query: { enabled: Boolean(gym) } });
  const roster = useGetClassRoster(gymId, id, { query: { enabled: Boolean(gym) } });
  const types = useGetClassTypes(gymId, { includeArchived: true }, { query: { enabled: Boolean(gym) } });
  const [openedAt] = useState(() => Date.now());
  const s = session.data;
  const canMark = Boolean(s) && openedAt >= Date.parse(s!.startsAt) - 30 * 60_000 && openedAt <= Date.parse(s!.endsAt) + 24 * 3_600_000;
  const shown = (roster.data ?? []).filter((r) => r.status !== 'Cancelled');

  return (
    <Screen title={types.data?.find((c) => c.id === s?.classTypeId)?.name ?? ' '} subtitle={t('mobile.roster.count', { count: shown.length })} back>
      {(roster.isError || session.isError) && <ErrorMessage error={roster.error ?? session.error} onRetry={() => void roster.refetch()} />}
      {s && s.status === 'Scheduled' && s.minParticipants != null && Date.parse(s.startsAt) > openedAt && <Minimum gymId={gymId} session={s} />}
      <Text className="font-inter text-sm text-muted-foreground">{t(canMark ? 'roster.hint' : 'roster.notYet')}</Text>
      {roster.isSuccess && shown.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('roster.empty')}</Text>}
      {shown.length > 0 && (
        <View className="overflow-hidden rounded-lg border border-border bg-surface">
          {shown.map((entry) => (
            <Row key={entry.bookingId} gymId={gymId} sessionId={id} entry={entry} canMark={canMark} />
          ))}
        </View>
      )}
    </Screen>
  );
}

function Row({ gymId, sessionId, entry, canMark }: { gymId: string; sessionId: string; entry: RosterEntry; canMark: boolean }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const name = `${entry.firstName} ${entry.lastName}`.trim() || t('roster.unknown');
  const mark = useMutation({
    mutationFn: (attended: boolean) => markAttendance(gymId, entry.bookingId, { attended }),
    meta: { handlesErrors: true },
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: getGetClassRosterQueryKey(gymId, sessionId) }),
  });
  const option = (attended: boolean) => {
    const on = entry.status === (attended ? 'Attended' : 'NoShow');
    const label = attended ? t('roster.came') : t('roster.noShow');
    return (
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={`${label}: ${name}`}
        accessibilityState={{ selected: on, disabled: mark.isPending }}
        disabled={mark.isPending || on}
        onPress={() => mark.mutate(attended)}
        className={`rounded-full px-3 py-1.5 ${on ? (attended ? 'bg-success-subtle' : 'bg-danger-subtle') : 'border border-strong'}`}
      >
        <Text className={`font-inter-medium text-sm ${on ? (attended ? 'text-success-text' : 'text-danger-text') : 'text-foreground'}`}>{label}</Text>
      </Pressable>
    );
  };

  return (
    <View className="gap-2 border-b border-border px-4 py-3">
      <View className="flex-row items-center justify-between gap-3">
        <Text className="flex-1 font-inter-semibold text-base text-foreground">{name}</Text>
        {canMark && entry.status !== 'LateCancelled' ? (
          <View className="flex-row gap-2">
            {option(true)}
            {option(false)}
          </View>
        ) : (
          <Text className="font-inter text-sm text-muted-foreground">{t(`roster.statuses.${entry.status}`)}</Text>
        )}
      </View>
      {mark.isError && <ErrorMessage error={mark.error} />}
    </View>
  );
}

/** Minimum group size (#49): how many are missing, and "Run anyway" for the class's trainer before the check runs. */
function Minimum({ gymId, session }: { gymId: string; session: ClassSessionResponse }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const missing = Math.max(0, (session.minParticipants ?? 0) - session.bookedCount);
  const run = useMutation({
    mutationFn: () => runClassAnyway(gymId, session.id),
    meta: { handlesErrors: true },
    onSuccess: (updated) => queryClient.setQueryData(getGetClassSessionQueryKey(gymId, session.id), updated),
  });
  const text = session.runAnyway
    ? t('schedule.runsAnyway')
    : session.minCheckedAt || missing === 0
      ? t('schedule.minimumReached')
      : t('schedule.minimumMissing', { count: missing });

  return (
    <View className="gap-3 rounded-lg bg-info-subtle p-3">
      <Text className="font-inter-medium text-sm text-info-text">{text}</Text>
      {!session.runAnyway && !session.minCheckedAt && missing > 0 && (
        <Pressable accessibilityRole="button" disabled={run.isPending} onPress={() => run.mutate()} className="self-start rounded-full border border-strong px-4 py-2">
          <Text className="font-inter-medium text-sm text-foreground">{t('schedule.runAnyway')}</Text>
        </Pressable>
      )}
      {run.isError && <ErrorMessage error={run.error} />}
    </View>
  );
}
