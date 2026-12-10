import { router } from 'expo-router';
import { useTranslation } from 'react-i18next';
import { Text, View } from 'react-native';
import { useGetPublicOffers } from '@liftarena/shared/api';
import type { Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { OfferCard } from '@/components/OfferCard';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';

/** The gym's offers (#35): what a member can buy in the app. */
export default function Offers() {
  const { t, i18n } = useTranslation();
  const { gym } = useSelectedGym();
  const offers = useGetPublicOffers(gym?.slug ?? '', { query: { enabled: Boolean(gym) } });
  return (
    <Screen back title={t('mobile.offers.title')} subtitle={gym?.name}>
      {offers.isError && <ErrorMessage error={offers.error} onRetry={() => void offers.refetch()} />}
      {offers.isPending && <View className="h-32 rounded-lg bg-muted" />}
      {offers.data?.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('mobile.offers.none')}</Text>}
      {offers.data?.map((offer) => (
        <OfferCard key={offer.id} offer={offer} language={i18n.language as Language} onPress={() => router.push({ pathname: '/offers/[id]', params: { id: offer.id } })} />
      ))}
    </Screen>
  );
}
