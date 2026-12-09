import { router } from 'expo-router';
import { ArrowLeftRight } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { Pressable, Text } from 'react-native';
import { useGetMyGyms, useGetPublicGym } from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { MembershipCard } from '@/components/MembershipCard';
import { Placeholder, Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useTheme } from '@/theme/ThemeProvider';

/**
 * Home: the selected gym, the gym switcher for people in several gyms (design/screens.md) and the member's membership
 * (#32). Occupancy and the next booking come later.
 */
export default function Home() {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const { gym: selected } = useSelectedGym();
  const gym = useGetPublicGym(selected?.slug ?? '', { query: { enabled: Boolean(selected) } });
  const myGyms = useGetMyGyms();
  const severalGyms = (myGyms.data?.length ?? 0) > 1;

  return (
    <Screen title={gym.data?.name ?? selected?.name}>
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
      {selected && <MembershipCard gymId={selected.id} />}
      <Placeholder text={t('mobile.placeholder')} />
    </Screen>
  );
}
