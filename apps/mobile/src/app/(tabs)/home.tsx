import { router } from 'expo-router';
import { ArrowLeftRight, FileSignature } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import { useGetMyGyms, useGetMyWaiver, useGetPublicGym } from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { MembershipCard } from '@/components/MembershipCard';
import { OccupancyCard } from '@/components/OccupancyCard';
import { Placeholder, Screen } from '@/components/Screen';
import { DemoBanner } from '@/demo/demo';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { MessagesButton } from '@/components/MessagesButton';
import { NotificationBell } from '@/components/NotificationBell';
import { useTheme } from '@/theme/ThemeProvider';

/**
 * Home: the selected gym, the gym switcher for people in several gyms (design/screens.md) and the member's membership
 * (#32), and how many people are in now, live (#170). The next booking comes later.
 */
export default function Home() {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const { gym: selected } = useSelectedGym();
  const gym = useGetPublicGym(selected?.slug ?? '', { query: { enabled: Boolean(selected) } });
  const myGyms = useGetMyGyms();
  const severalGyms = (myGyms.data?.length ?? 0) > 1;
  const waiver = useGetMyWaiver(selected?.id ?? '', { query: { enabled: Boolean(selected) } });

  return (
    <Screen title={gym.data?.name ?? selected?.name}>
      <DemoBanner />
      <View className="flex-row justify-end gap-2">
        <MessagesButton gymId={selected?.id} />
        <NotificationBell gymId={selected?.id} />
      </View>
      {severalGyms && (
        <Pressable
          accessibilityRole="button"
          onPress={() => router.push('/choose-gym')}
          className="min-h-10 flex-row items-center gap-2 self-start rounded-full border border-strong px-3"
        >
          <ArrowLeftRight size={16} color={palette['--color-text-primary']} />
          <Text className="font-inter-medium text-sm text-foreground">{t('account.switchGym')}</Text>
        </Pressable>
      )}
      {gym.data?.tagline && <Text className="font-inter text-base text-muted-foreground">{gym.data.tagline}</Text>}
      {gym.isError && <ErrorMessage error={gym.error} onRetry={() => void gym.refetch()} />}
      {waiver.data?.needsSignature && (
        <Pressable
          accessibilityRole="button"
          onPress={() => router.push('/waiver')}
          className="flex-row items-center gap-3 rounded-xl border border-warning bg-warning-subtle p-4"
        >
          <FileSignature size={22} color={palette['--color-status-warning-text']} />
          <View className="flex-1">
            <Text className="font-inter-semibold text-base text-warning-text">{t('mobile.waiver.bannerTitle')}</Text>
            <Text className="font-inter text-sm text-warning-text">{t('mobile.waiver.bannerBody')}</Text>
          </View>
        </Pressable>
      )}
      {selected && <OccupancyCard gymId={selected.id} locations={gym.data?.locations ?? []} />}
      {selected && <MembershipCard gymId={selected.id} />}
      <Placeholder text={t('mobile.placeholder')} />
    </Screen>
  );
}
