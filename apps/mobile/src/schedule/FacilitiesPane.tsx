import { router } from 'expo-router';
import { ChevronRight } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import { useGetFacilities, useGetLocations } from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useTheme } from '@/theme/ThemeProvider';

/** Schedule → Facilities (#127): sauna, courts. Booked ones open their slots; walk-in ones say to scan at the door. */
export function FacilitiesPane() {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? '';
  const facilities = useGetFacilities(gymId, { query: { enabled: Boolean(gym) } });
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gym) } });
  const many = (locations.data?.length ?? 0) > 1;

  return (
    <View className="gap-3">
      {facilities.isError && <ErrorMessage error={facilities.error} onRetry={() => void facilities.refetch()} />}
      {facilities.isSuccess && facilities.data.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('mobile.facilities.none')}</Text>}
      {facilities.data?.map((f) => {
        const where = many ? locations.data?.find((l) => l.id === f.locationId)?.name : null;
        const body = (
          <View className="flex-1">
            <Text className="font-inter-semibold text-base text-foreground">{f.name}</Text>
            <Text className="font-inter text-sm text-muted-foreground">
              {f.requiresBooking ? t('mobile.facilities.bookSlot', { minutes: f.slotMinutes }) : t('mobile.facilities.walkIn')}
              {where ? ` · ${where}` : ''}
            </Text>
          </View>
        );
        return f.requiresBooking ? (
          <Pressable
            key={f.spaceId}
            accessibilityRole="button"
            onPress={() => router.push({ pathname: '/facility/[id]', params: { id: f.spaceId } })}
            className="flex-row items-center gap-3 rounded-lg border border-border bg-surface p-4"
          >
            {body}
            <ChevronRight size={20} color={palette['--color-text-muted']} />
          </Pressable>
        ) : (
          <View key={f.spaceId} className="flex-row items-center gap-3 rounded-lg border border-border bg-surface p-4">
            {body}
          </View>
        );
      })}
    </View>
  );
}
