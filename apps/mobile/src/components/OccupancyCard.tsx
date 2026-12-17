import { Users } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { Text, View } from 'react-native';
import { useGetGymOccupancy, type PublicLocationResponse } from '@liftarena/shared/api';
import { useWatch } from '@/live/live';
import { useTheme } from '@/theme/ThemeProvider';

function WatchLocation({ gymId, locationId }: { gymId: string; locationId: string }) {
  useWatch('Occupancy', gymId, locationId); // check-ins refresh the count live (#170)
  return null;
}

/** "~42 people in now" per location (Module 4 occupancy), hidden when the gym doesn't show it to members. */
export function OccupancyCard({ gymId, locations }: { gymId: string; locations: PublicLocationResponse[] }) {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const occupancy = useGetGymOccupancy(gymId, { query: { refetchInterval: 120_000 } });
  if (!occupancy.data?.shown || occupancy.data.locations.length === 0) return null;
  const several = occupancy.data.locations.length > 1;
  return (
    <View className="gap-2 rounded-xl border border-border bg-surface p-4">
      {occupancy.data.locations.map((l) => (
        <View key={l.locationId} className="flex-row items-center gap-3">
          <WatchLocation gymId={gymId} locationId={l.locationId} />
          <Users size={20} color={palette['--color-text-secondary']} />
          <Text className="flex-1 font-inter text-base text-foreground">
            {several && `${locations.find((x) => x.id === l.locationId)?.name ?? ''} · `}
            {t('mobile.occupancy.peopleIn', { count: l.peopleIn })}
          </Text>
        </View>
      ))}
    </View>
  );
}
