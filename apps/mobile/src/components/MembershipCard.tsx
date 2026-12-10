import { router } from 'expo-router';
import { ChevronRight, CreditCard } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import { useGetMyPlans, type MemberPlanResponse } from '@liftarena/shared/api';
import { formatDate, type Language } from '@liftarena/shared/format';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { useTheme } from '@/theme/ThemeProvider';

/** Plans that still matter to the member: running, overdue or frozen (not expired or cancelled ones). */
const current = (plan: MemberPlanResponse) => plan.status === 'Active' || plan.status === 'PastDue' || plan.status === 'Frozen';

/**
 * "Your membership" on Home (#32): what the member has, until when, and what's left, with a way to the gym's offers
 * (buying by card, #35). Tapping a plan opens My membership (#36: cancel, freeze, new card).
 */
export function MembershipCard({ gymId }: { gymId: string }) {
  const { t, i18n } = useTranslation();
  const { palette } = useTheme();
  const plans = useGetMyPlans(gymId, { query: { enabled: Boolean(gymId) } });
  const language = i18n.language as Language;
  const mine = (plans.data ?? []).filter(current);

  return (
    <View className="gap-3 rounded-xl border border-border bg-surface p-4">
      <View className="flex-row items-center gap-2">
        <CreditCard size={20} color={palette['--color-text-secondary']} />
        <Text accessibilityRole="header" className="font-inter-semibold text-lg text-foreground">
          {t('mobile.membership.title')}
        </Text>
      </View>
      {plans.isError && <ErrorMessage error={plans.error} onRetry={() => void plans.refetch()} />}
      {plans.data && mine.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('mobile.membership.none')}</Text>}
      {plans.data && (
        <Button variant={mine.length === 0 ? 'primary' : 'outline'} onPress={() => router.push('/offers')}>
          {t('mobile.offers.see')}
        </Button>
      )}
      {mine.map((plan) => (
        <Pressable
          key={plan.id}
          accessibilityRole="button"
          accessibilityHint={t('mobile.membership.manage')}
          onPress={() => router.push({ pathname: '/membership/[id]', params: { id: plan.id } })}
          className="gap-1 rounded-lg active:bg-muted"
        >
          <View className="flex-row items-center justify-between gap-2">
            <Text className="flex-1 font-inter-semibold text-base text-foreground">{plan.planName}</Text>
            <Text
              className={`rounded-full px-2 py-0.5 font-inter-medium text-xs ${plan.status === 'Active' ? 'bg-success-subtle text-success-text' : 'bg-warning-subtle text-warning-text'}`}
            >
              {t(`desk.statuses.${plan.status}`)}
            </Text>
            <ChevronRight size={20} color={palette['--color-text-secondary']} />
          </View>
          <Text className="font-inter text-sm text-muted-foreground">
            {t('desk.validUntil', { date: formatDate(plan.currentPeriodEnd.slice(0, 10), language) })}
          </Text>
          {plan.allowances
            .filter((a) => a.remaining !== null && a.remaining !== undefined)
            .map((a) => (
              <Text key={a.serviceId} className="font-inter text-sm text-foreground">
                {a.serviceName}: {t('mobile.membership.left', { count: a.remaining ?? 0, total: a.quantity ?? 0 })}
              </Text>
            ))}
        </Pressable>
      ))}
    </View>
  );
}
