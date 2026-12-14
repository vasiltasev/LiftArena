import { router } from 'expo-router';
import { ChevronRight } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import { useGetAppointmentServices } from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useTheme } from '@/theme/ThemeProvider';

/** Schedule → Appointments (#126): the services members can book with a person (PT, massage, …). */
export function AppointmentsPane() {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const { gym } = useSelectedGym();
  const services = useGetAppointmentServices(gym?.id ?? '', { query: { enabled: Boolean(gym) } });

  return (
    <View className="gap-3">
      {services.isError && <ErrorMessage error={services.error} onRetry={() => void services.refetch()} />}
      {services.isSuccess && services.data.length === 0 && (
        <Text className="font-inter text-base text-muted-foreground">{t('mobile.appointments.noServices')}</Text>
      )}
      {services.data?.map((s) => (
        <Pressable
          key={s.serviceId}
          accessibilityRole="button"
          onPress={() => router.push({ pathname: '/appointment/book', params: { serviceId: s.serviceId } })}
          className="flex-row items-center gap-3 rounded-lg border border-border bg-surface p-4"
        >
          <View className="flex-1">
            <Text className="font-inter-semibold text-base text-foreground">{s.name}</Text>
            <Text className="font-inter text-sm text-muted-foreground">
              {t('catalog.minutes', { count: s.durationMinutes ?? 60 })}
              {s.requiresApproval ? ` · ${t('mobile.appointments.needsApproval')}` : ''}
            </Text>
          </View>
          <ChevronRight size={20} color={palette['--color-text-muted']} />
        </Pressable>
      ))}
    </View>
  );
}
