import { useTranslation } from 'react-i18next';
import { Text, View } from 'react-native';
import { useGetMyPayments } from '@liftarena/shared/api';
import { formatDate, formatMoney, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';

/** My payments at the selected gym (#35): card payments and what the desk recorded. Receipts also arrive by email. */
export default function MyPayments() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { gym } = useSelectedGym();
  const payments = useGetMyPayments(gym?.id ?? '', { query: { enabled: Boolean(gym) } });
  return (
    <Screen back title={t('mobile.payments.title')} subtitle={gym?.name}>
      {payments.isError && <ErrorMessage error={payments.error} onRetry={() => void payments.refetch()} />}
      {payments.data?.items.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('mobile.payments.none')}</Text>}
      {payments.data?.items.map((p) => (
        <View key={p.id} className="flex-row items-center justify-between gap-3 rounded-lg border border-border bg-surface p-4">
          <View className="flex-1 gap-1">
            <Text className="font-inter-semibold text-base text-foreground">{p.description}</Text>
            <Text className="font-inter text-sm text-muted-foreground">
              {`${formatDate(p.paidAt.slice(0, 10), language)} · ${t(`mobile.payments.methods.${p.method}`)}`}
            </Text>
          </View>
          <Text className="font-inter-semibold text-base text-foreground">{formatMoney(p.amount, language)}</Text>
        </View>
      ))}
    </Screen>
  );
}
