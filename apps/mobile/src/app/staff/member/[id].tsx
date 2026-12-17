import { router, useLocalSearchParams } from 'expo-router';
import { useTranslation } from 'react-i18next';
import { Text, View } from 'react-native';
import { useGetLocations, useGetMyMemberPlans } from '@liftarena/shared/api';
import { formatDate, type Language } from '@liftarena/shared/format';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { zonedDate } from '@/schedule/days';

/** One of my members (#128): log their workout (#184), their plans and what's left of each service. */
export default function MyMember() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { id, name } = useLocalSearchParams<{ id: string; name?: string }>();
  const { gym } = useSelectedGym();
  const zone = useGetLocations(gym?.id ?? '', { query: { enabled: Boolean(gym) } }).data?.find((l) => l.isActive)?.timeZone ?? 'Europe/Skopje';
  const plans = useGetMyMemberPlans(gym?.id ?? '', id, { query: { enabled: Boolean(gym) } });

  return (
    <Screen title={name ?? ' '} subtitle={gym?.name} back>
      <Button onPress={() => router.push({ pathname: '/staff/member/log', params: { id, name: name ?? '' } })}>{t('mobile.workouts.logForMember')}</Button>
      {plans.isError && <ErrorMessage error={plans.error} onRetry={() => void plans.refetch()} />}
      {plans.isSuccess && plans.data.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('mobile.members.noPlan')}</Text>}
      {plans.data?.map((p) => (
        <View key={p.id} className="gap-2 rounded-lg border border-border bg-surface p-4">
          <Text className="font-inter-semibold text-base text-foreground">{p.planName}</Text>
          <Text className="font-inter text-sm text-muted-foreground">
            {t(`desk.statuses.${p.status}`)}
            {` · ${t('mobile.members.until', { date: formatDate(zonedDate(p.currentPeriodEnd, zone), language) })}`}
          </Text>
          {p.allowances
            .filter((a) => a.remaining != null)
            .map((a) => (
              <Text key={a.serviceId} className="font-inter text-sm text-foreground">
                {t('mobile.members.left', { service: a.serviceName, count: a.remaining ?? 0 })}
              </Text>
            ))}
        </View>
      ))}
    </Screen>
  );
}
