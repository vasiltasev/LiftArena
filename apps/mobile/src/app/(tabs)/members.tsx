import { router } from 'expo-router';
import { UserRound } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { Image, Pressable, Text, View } from 'react-native';
import { useGetLocations, useGetMyMembers, type MyMemberResponse } from '@liftarena/shared/api';
import { formatTime, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { reachableStorageUrl } from '@/lib/env';
import { useTheme } from '@/theme/ThemeProvider';

/**
 * Trainer tab "My members" (#128): the people assigned to me, those in the gym now at the top (for switching between
 * people on the floor), then everyone else. Tap for their plan and what's left.
 */
export default function MyMembers() {
  const { t } = useTranslation();
  const { gym } = useSelectedGym();
  const list = useGetMyMembers(gym?.id ?? '', { query: { enabled: Boolean(gym), refetchInterval: 60_000 } });
  const zone = useGetLocations(gym?.id ?? '', { query: { enabled: Boolean(gym) } }).data?.find((l) => l.isActive)?.timeZone ?? 'Europe/Skopje';
  const inGym = (list.data ?? []).filter((m) => m.inGymSince);
  const others = (list.data ?? []).filter((m) => !m.inGymSince);

  return (
    <Screen title={t('mobile.tabs.members')} subtitle={gym?.name}>
      {list.isError && <ErrorMessage error={list.error} onRetry={() => void list.refetch()} />}
      {list.isSuccess && list.data.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('mobile.members.none')}</Text>}
      {inGym.length > 0 && <Section title={t('mobile.members.inGym', { count: inGym.length })} members={inGym} zone={zone} />}
      {others.length > 0 && <Section title={t('mobile.members.all')} members={others} zone={zone} />}
    </Screen>
  );
}

function Section({ title, members, zone }: { title: string; members: MyMemberResponse[]; zone: string }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { palette } = useTheme();
  return (
    <View className="gap-2">
      <Text className="font-inter-semibold text-base text-foreground">{title}</Text>
      <View className="overflow-hidden rounded-lg border border-border bg-surface">
        {members.map((m) => {
          const name = `${m.firstName} ${m.lastName}`.trim() || t('roster.unknown');
          return (
            <Pressable
              key={m.gymUserId}
              accessibilityRole="button"
              onPress={() => router.push({ pathname: '/staff/member/[id]', params: { id: m.gymUserId, name } })}
              className="flex-row items-center gap-3 border-b border-border px-4 py-3"
            >
              <View className="h-10 w-10 items-center justify-center overflow-hidden rounded-full bg-muted">
                {m.photoUrl ? (
                  <Image source={{ uri: reachableStorageUrl(m.photoUrl) }} className="h-10 w-10" accessibilityIgnoresInvertColors />
                ) : (
                  <UserRound size={20} color={palette['--color-text-secondary']} />
                )}
              </View>
              <View className="flex-1">
                <Text className="font-inter-semibold text-base text-foreground">{name}</Text>
                <Text className="font-inter text-sm text-muted-foreground" numberOfLines={1}>
                  {(m.assignments.length > 0 ? m.assignments : [{ type: m.type, planName: m.planName }])
                    .map((x) => t(`mobile.members.types.${x.type}`) + (x.planName ? ` · ${x.planName}` : ''))
                    .join(' + ')}
                </Text>
              </View>
              {m.inGymSince && (
                <Text className="rounded-full bg-success-subtle px-2 py-0.5 font-inter-medium text-xs text-success-text">
                  {t('mobile.members.since', { time: formatTime(m.inGymSince, language, zone) })}
                </Text>
              )}
            </Pressable>
          );
        })}
      </View>
    </View>
  );
}
