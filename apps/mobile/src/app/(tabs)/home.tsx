import { useTranslation } from 'react-i18next';
import { Text } from 'react-native';
import { useGetPublicGym } from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Placeholder, Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';

/** Home placeholder: shows the selected gym from the API (occupancy, membership, next booking come later). */
export default function Home() {
  const { t } = useTranslation();
  const { gym: selected } = useSelectedGym();
  const gym = useGetPublicGym(selected?.slug ?? '', { query: { enabled: Boolean(selected) } });

  return (
    <Screen title={gym.data?.name ?? selected?.name}>
      {gym.data?.tagline && <Text className="font-inter text-base text-muted-foreground">{gym.data.tagline}</Text>}
      {gym.isError && <ErrorMessage error={gym.error} onRetry={() => void gym.refetch()} />}
      <Placeholder text={t('mobile.placeholder')} />
    </Screen>
  );
}
