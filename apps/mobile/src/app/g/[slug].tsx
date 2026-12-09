import { useMutation, useQueryClient } from '@tanstack/react-query';
import { router, useLocalSearchParams } from 'expo-router';
import { MapPin } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { Image, Text, View } from 'react-native';
import {
  ApiError,
  getGetMyGymsQueryKey,
  joinGym,
  useGetMyGyms,
  useGetPublicGym,
  useGetPublicOffers,
  type DayHoursDto,
  type PublicOfferResponse,
} from '@liftarena/shared/api';
import { formatMoney, type Language } from '@liftarena/shared/format';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { reachableStorageUrl } from '@/lib/env';
import { useTheme } from '@/theme/ThemeProvider';

const week = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'] as const;

/**
 * A gym's preview in the app (#27): from search, from the scanned poster, or from a liftarena://g/{slug} link. Shows
 * what the public page shows and one action: Join (no purchase needed), or Open for a gym the person is already in.
 */
export default function GymPreview() {
  const { t, i18n } = useTranslation();
  const { palette } = useTheme();
  const { slug = '' } = useLocalSearchParams<{ slug: string }>();
  const queryClient = useQueryClient();
  const { selectGym } = useSelectedGym();
  const gym = useGetPublicGym(slug);
  const offers = useGetPublicOffers(slug, { query: { enabled: gym.isSuccess } });
  const myGyms = useGetMyGyms();
  const language = i18n.language as Language;
  const mine = myGyms.data?.find((g) => g.gymId === gym.data?.id && g.myStatus === 'Active');

  const open = async () => {
    if (!gym.data) return;
    await selectGym({ id: gym.data.id, slug: gym.data.slug, name: gym.data.name });
    router.replace('/home');
  };

  const join = useMutation({
    mutationFn: () => joinGym(gym.data!.id),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: getGetMyGymsQueryKey() });
      await open();
    },
  });
  const needsEmergencyContact = join.error instanceof ApiError && join.error.code === 'tenancy.emergency_contact_required';

  if (gym.isError) {
    return (
      <Screen back>
        <ErrorMessage error={gym.error} onRetry={() => void gym.refetch()} />
      </Screen>
    );
  }
  if (!gym.data) {
    return <Screen back />;
  }

  const page = gym.data;
  return (
    <Screen back title={page.name} subtitle={page.tagline ?? undefined}>
      {page.branding.heroImageUrl && (
        <Image source={{ uri: reachableStorageUrl(page.branding.heroImageUrl) }} accessibilityIgnoresInvertColors className="h-40 w-full rounded-xl" resizeMode="cover" />
      )}
      {page.branding.logoUrl && (
        <Image source={{ uri: reachableStorageUrl(page.branding.logoUrl) }} accessibilityLabel={page.name} className="h-14 w-40" resizeMode="contain" />
      )}

      {mine ? (
        <Button onPress={() => void open()}>{t('mobile.gymPreview.open')}</Button>
      ) : (
        <View className="gap-2">
          <Button onPress={() => join.mutate()} loading={join.isPending}>
            {t('mobile.gymPreview.join')}
          </Button>
          <Text className="font-inter text-sm text-muted-foreground">{t('mobile.gymPreview.joinHint')}</Text>
        </View>
      )}
      {needsEmergencyContact ? (
        <View className="gap-2 rounded-lg bg-warning-subtle p-3">
          <Text accessibilityRole="alert" className="font-inter text-sm text-warning-text">
            {t('errors.tenancy.emergency_contact_required')}
          </Text>
          <Button variant="outline" onPress={() => router.push('/account/details')}>
            {t('mobile.gymPreview.addEmergencyContact')}
          </Button>
        </View>
      ) : (
        join.isError && <ErrorMessage error={join.error} />
      )}

      {offers.data && offers.data.length > 0 && (
        <View className="gap-2">
          <Text accessibilityRole="header" className="font-inter-semibold text-lg text-foreground">
            {t('gymPage.offers')}
          </Text>
          {offers.data.map((offer) => (
            <Offer key={offer.id} offer={offer} language={language} />
          ))}
        </View>
      )}

      {page.locations.map((location) => (
        <View key={location.id} className="gap-2 rounded-lg border border-border bg-surface p-4">
          <Text className="font-inter-semibold text-base text-foreground">{location.name}</Text>
          {(location.address || location.city) && (
            <View className="flex-row items-center gap-1">
              <MapPin size={14} color={palette['--color-text-secondary']} />
              <Text className="font-inter text-sm text-muted-foreground">{[location.address, location.city].filter(Boolean).join(', ')}</Text>
            </View>
          )}
          <Hours hours={location.hours} />
        </View>
      ))}
    </Screen>
  );
}

function Offer({ offer, language }: { offer: PublicOfferResponse; language: Language }) {
  const { t } = useTranslation();
  return (
    <View className="gap-1 rounded-lg border border-border bg-surface p-4">
      <Text className="font-inter-semibold text-base text-foreground">{offer.name}</Text>
      <Text className="font-inter-bold text-xl text-foreground">{formatMoney(offer.price, language)}</Text>
      <Text className="font-inter text-sm text-muted-foreground">
        {offer.billingType === 'Recurring'
          ? t(offer.interval === 'Year' ? 'gymPage.everyYear' : 'gymPage.everyMonth')
          : t('gymPage.validDays', { count: offer.validityDays ?? 0 })}
      </Text>
      <Text className="font-inter text-sm text-foreground">{offer.entitlements.map((e) => e.serviceName).join(' · ')}</Text>
    </View>
  );
}

function Hours({ hours }: { hours: readonly DayHoursDto[] }) {
  const { t } = useTranslation();
  return (
    <View>
      {week.map((day) => {
        const intervals = hours.find((h) => h.dayOfWeek === day)?.intervals ?? [];
        const allDay = intervals.length === 1 && intervals[0]!.opensTimeLocal === '00:00' && intervals[0]!.closesTimeLocal === '00:00';
        const text = intervals.length === 0 ? t('settings.closedDay') : allDay ? t('settings.allDay') : intervals.map((i) => `${i.opensTimeLocal}–${i.closesTimeLocal}`).join(', ');
        return (
          <View key={day} className="flex-row justify-between py-0.5">
            <Text className="font-inter text-sm text-foreground">{t(`settings.days.${day}`)}</Text>
            <Text className={`font-inter text-sm ${intervals.length ? 'text-foreground' : 'text-muted-foreground'}`}>{text}</Text>
          </View>
        );
      })}
    </View>
  );
}
